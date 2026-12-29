"""Build a standalone APK with the Android SDK, the JDK and the Python standard library."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parent
MAIN = ROOT / "app" / "src" / "main"
BUILD = ROOT / "build"
MANIFEST = MAIN / "AndroidManifest.xml"
API, TOOLS = "36", "36.0.0"
ANDROID = "{http://schemas.android.com/apk/res/android}"


def run(*args, cwd=None):
    subprocess.run(list(map(str, args)), check=True, cwd=cwd)


def jdk(cmd):
    home = os.getenv("JAVA_HOME")
    suffix = ".exe" if os.name == "nt" else ""
    return str(Path(home).resolve() / "bin" / (cmd + suffix)) if home else cmd


def test_packs():
    package = Path("io/github/emojihub/qq")
    BUILD.mkdir(exist_ok=True)
    with TemporaryDirectory(dir=BUILD) as classes:
        run(jdk("javac"), "-encoding", "UTF-8", "--release", "8", "-Xlint:-options",
            "-d", classes, MAIN / "java" / package / "Packs.java",
            ROOT / "test" / package / "PackChecks.java")
        run(jdk("java"), "-Dfile.encoding=UTF-8", "-cp", classes, "io.github.emojihub.qq.PackChecks")


def build(release):
    sdk = os.getenv("ANDROID_HOME") or os.getenv("ANDROID_SDK_ROOT")
    if not sdk:
        sys.exit("Set ANDROID_HOME to the Android SDK directory.")
    sdk = Path(sdk).resolve()
    tools = sdk / "build-tools" / TOOLS
    android = sdk / "platforms" / ("android-" + API) / "android.jar"
    suffix = ".exe" if os.name == "nt" else ""
    if not android.is_file() or not (tools / "lib/d8.jar").is_file():
        sys.exit(f"Install SDK Platform {API} and Android Build Tools {TOOLS} under {sdk}")
    tree = ET.parse(MANIFEST).getroot()
    version = tree.get(ANDROID + "versionName")
    minimum = tree.find("uses-sdk").get(ANDROID + "minSdkVersion")
    BUILD.mkdir(exist_ok=True)
    if release:
        if not os.getenv("HUB_KEYSTORE") or not os.getenv("HUB_KEY_PASS"):
            sys.exit("Release builds require HUB_KEYSTORE and HUB_KEY_PASS. See android/README.md.")
        key = Path(os.environ["HUB_KEYSTORE"]).resolve(strict=True)
        alias = os.getenv("HUB_KEY_ALIAS", "emojihub")
        if ROOT.parent in key.parents:
            sys.exit("Keep signing keys outside this repository.")
    else:
        alias, key = "test", BUILD / "local-test.p12"
        os.environ["HUB_KEY_PASS"] = "android"
        if not key.exists():
            run(jdk("keytool"), "-genkeypair", "-alias", alias, "-keystore", key, "-storetype", "PKCS12",
                "-storepass:env", "HUB_KEY_PASS", "-keyalg", "RSA", "-keysize", "2048",
                "-validity", "3650", "-dname", "CN=Emoji Hub Local Test")
    apk = BUILD / ("EmojiHub-Android-v" + version + ("" if release else "-test") + ".apk")
    with TemporaryDirectory(dir=BUILD) as temp:
        tmp = Path(temp)
        assets, gen, classes, dex = [tmp / d for d in ("assets", "gen", "classes", "dex")]
        for d in (assets, gen, classes, dex):
            d.mkdir()
        # Only the public search dictionary is shared with the Windows project.
        shutil.copyfile(ROOT.parent / "catalog.json", assets / "catalog.json")
        aapt = tools / ("aapt2" + suffix)
        run(aapt, "compile", "--dir", MAIN / "res", "-o", tmp / "resources.zip")
        run(aapt, "link", "-I", android, "-A", assets, "--manifest", MANIFEST,
            "--java", gen, "-o", tmp / "resources.apk", tmp / "resources.zip")
        java_files = sorted((MAIN / "java").rglob("*.java")) + sorted(gen.rglob("*.java"))
        run(jdk("javac"), "-encoding", "UTF-8", "--release", "8", "-Xlint:-options",
            "-classpath", android, "-d", classes, *java_files)
        with zipfile.ZipFile(tmp / "classes.jar", "w") as jar:
            for f in sorted(classes.rglob("*.class")):
                jar.write(f, f.relative_to(classes).as_posix())
        run(jdk("java"), "-Xmx768m", "-cp", tools / "lib/d8.jar", "com.android.tools.r8.D8",
            "--release", "--lib", android, "--min-api", minimum, "--output", dex, tmp / "classes.jar")
        with zipfile.ZipFile(tmp / "resources.apk", "a") as package:
            package.write(dex / "classes.dex", "classes.dex", compress_type=zipfile.ZIP_DEFLATED)
        run(tools / ("zipalign" + suffix), "-f", "4", tmp / "resources.apk", tmp / "aligned.apk")
        signer = [jdk("java"), "-jar", tools / "lib/apksigner.jar"]
        # Some Windows JDKs lose non-ASCII user profile names in command-line arguments.
        run(*signer, "sign", "--ks", key.name, "--ks-key-alias", alias, "--ks-pass", "env:HUB_KEY_PASS",
            "--key-pass", "env:HUB_KEY_PASS", "--v4-signing-enabled", "false",
            "--out", tmp / "signed.apk", tmp / "aligned.apk", cwd=key.parent)
        run(*signer, "verify", "--verbose", "--print-certs", tmp / "signed.apk")
        run(tools / ("zipalign" + suffix), "-c", "4", tmp / "signed.apk")
        (tmp / "signed.apk").replace(apk)
    print("APK:", apk)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--release", action="store_true", help="Sign with the private key configured in the environment")
    mode.add_argument("--test", action="store_true", help="Run the ZIP checks with the JDK only")
    options = parser.parse_args()
    if options.test:
        test_packs()
    else:
        build(options.release)
