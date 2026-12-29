<p align="center">
  <img src="./logo.png" width="68" alt="">
</p>

<h1 align="center">表情快发　Emoji&nbsp;Hub&nbsp;for&nbsp;QQ</h1>

<p align="center">
  <strong>QQ 本地表情面板 · Windows x64 和 Android</strong><br>
  按系列整理 QQ 收藏、群聊表情和本地 GIF，用 ZIP 在电脑和手机之间互传。<br>
  电脑上点图放入 QQ 输入框，手机上点悬浮球选图，再通过 QQ 分享。
</p>

<p align="center">
  <a href="https://github.com/1813644081/emoji-hub-for-qq/releases/latest"><strong>下载 Windows 版</strong></a> · <a href="#快速上手">快速上手</a> · <a href="#常用操作">常用操作</a> · <a href="./docs/guide.md">使用指南</a><br>
  <a href="https://github.com/1813644081/emoji-hub-for-qq/releases/download/android-v0.1.0-beta.1/EmojiHub-Android-v0.1.0-beta.1.apk"><strong>下载 Android 测试版 APK</strong></a> · <a href="./android/README.md">悬浮球使用说明</a> · <a href="https://github.com/1813644081/emoji-hub-for-qq/releases/tag/android-v0.1.0-beta.1">测试版发布页</a>
</p>

<p align="center">
  <img src="./docs/images/panel.png" width="670" alt="表情快发的浅色面板。底栏可切换系列，当前显示「幻想乡」的 18 张表情，右上角提示点图放入 QQ 输入框。"><br>
  <sub>点底栏封面切换系列，鼠标停在 GIF 上可预览动画。东方 Q 版表情仅作演示，下载包不含表情库。</sub>
</p>

## 快速上手

**Android 9 及以上**　安装 [APK](https://github.com/1813644081/emoji-hub-for-qq/releases/download/android-v0.1.0-beta.1/EmojiHub-Android-v0.1.0-beta.1.apk) 后，点「导入 ZIP」或「选图片」。点「悬浮球」并允许显示在其他应用上层，回到 QQ 就能呼出面板。点「发到 QQ」后在 QQ 里选择联系人并确认。[查看安卓操作图解](./android/README.md)

**Windows x64**　在[下载页](https://github.com/1813644081/emoji-hub-for-qq/releases/latest)的 **Assets** 里按文件名结尾选一个压缩包。

- **完整版**（`-full.zip`）自带运行时，推荐首次使用时下载。
- **轻量版**（`-lite.zip`）适合已安装 .NET 10 桌面运行时 x64 的电脑。

解压到可写入的文件夹，双击 `表情快发.exe`。第一次打开时表情库是空的，选下面任意一种方式就能添加表情。

| 表情在哪里 | 怎么加到面板 |
| --- | --- |
| QQ 聊天 | 把图片[拖到面板](#收图和整理系列)，或复制后在面板按 `Ctrl + V`，选好系列再保存。 |
| QQ 收藏 | 按 `Ctrl + Shift + I` [导入已缓存的收藏](#导入-qq-收藏)，以后再按只补新图。 |
| 本地文件夹 | 按 `Ctrl + O` 选择图片文件夹，直接作为一个系列使用，原图留在原处。 |
| 朋友分享的 ZIP | 把[压缩包拖进面板](#分享和导入表情包)，勾选想要的系列，点「导入所选」。 |

### 在 QQ 里发第一张表情

1. 点一下准备回复的 **QQ 聊天输入框**。
2. 按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>E</kbd> 呼出面板，松开按键。也可以点托盘图标，或[换成自己的快捷键](#自定义呼出快捷键)。
3. 看到顶部显示「点图放入 QQ 输入框」后，单击表情。回到 QQ 核对草稿，**由你确认发送**。

点图会替换剪贴板内容。若顶部显示「点图复制」，回到聊天框按 `Ctrl + V` 即可。也可以把表情直接拖进 QQ。

## 导入 QQ 收藏

点面板顶部的向下箭头，或选「… → 导入 QQ 收藏」。首次导入会把所选账号在本机缓存的收藏原图放进「QQ 收藏」系列。以后只补新图，即使文件改了名，相同的图片也只导入一次。

**有些收藏没出现？** 可以用辅助滚动让 QQ 加载更多原图。

1. 打开 QQ 的表情面板，切到收藏页，把鼠标停在第一排表情上。
2. 按 `Ctrl + Alt + I` 并松开。保持鼠标不动，列表会向下滚动。
3. 到底后移动鼠标或再按一次快捷键，滚动就会停止，表情快发随后自动导入新图。

<details>
<summary>选择 QQ 账号，开启自动导入</summary>

右键面板顶部的向下箭头，或打开「… → QQ 收藏设置」。选好账号，勾选「表情快发运行时，自动导入 QQ 新缓存的收藏」，点「保存并导入」。不同账号的表情会分开保存。

<p align="center">
  <img src="./docs/images/qq-favorites.png" width="454" alt="QQ 收藏设置中可选择账号、查看导入目标和记录数量，并开启自动导入。">
</p>

自动导入只检查本机缓存。云端尚未加载的表情可能缺失，两边删除图片也互不影响。[查看缓存位置、辅助滚动和补图说明](./docs/guide.md#导入-qq-收藏)

</details>

## 收图和整理系列

把群友发来的「晚安」拖到「博丽灵梦」的底栏封面上，保存窗口就会预选这一套。拖到面板空白处则默认选中「群友表情包」。想单独攒一套晚安图，点「新建系列」，填好名称再点「新建并保存」。

<p align="center">
  <img src="./docs/images/chooser.png" width="336" alt="保存「晚安」时预选了博丽灵梦系列，也可以搜索其他系列或新建。">
  <img src="./docs/images/series.png" width="372" alt="编辑博丽灵梦系列，更换封面，填写巫女、博丽神社两个系列关键词，也可以置顶。">
</p>

- **编辑系列**　打开系列，按 `F2` 或点名称旁的铅笔，就能改名、换封面、添加系列关键词或置顶。也可以右键喜欢的表情，选「设为系列封面」。
- **一张图放进两套系列**　右键表情，选「复制到其他系列」。原图保留，重复检查只在目标系列内进行。
- **把常用图放在一起**　右键表情选「加入收藏」，以后点底栏爱心就能找到。这里是面板里的个人收藏，与导入的「QQ 收藏」系列分开。

## 用「摸鱼」搜到「晚安」

群友问「在干嘛」，你想回一张睡着的灵梦。右键这张「晚安」，选 **设置自定义关键词**，填入 `摸鱼 午休 困了`，点「保存」。

<p align="center">
  <img src="./docs/images/keywords.png" width="350" alt="给灵梦的「晚安」设置摸鱼、午休、困了三个关键词。">
  <img src="./docs/images/search.png" width="350" alt="跨系列搜索「摸鱼」，找到 8 张表情，第一行第三张是灵梦的「晚安」。">
</p>

按 `Ctrl + F` 搜索所有表情。示例库里搜 `摸鱼` 有 8 张图，加上角色名搜 `灵梦 摸鱼`，就只剩这张「晚安」。**用空格分开的词要同时匹配。**

- 搜 `巫女 午休`，可以用系列关键词「巫女」和单张表情的关键词「午休」找到同一张图。
- 搜 `灵梦 动图`，可以找灵梦的 GIF。
- 搜 `lingmeng shoudao`，可以在示例库里找到灵梦的「收到啦」。内置词典支持部分东方角色的拼音、别名和首字母。

**用键盘选图**　搜完按 <kbd>↓</kbd> 选中第一张，用方向键移动，按 <kbd>Enter</kbd> 就和点图一样。只记得系列名时，按 `Ctrl + G` 搜系列。

## 分享和导入表情包

**发给朋友**　右键底栏封面，选「导出此系列为 ZIP」。想一次分享多套，按 `Ctrl + E`，勾选系列，点「导出 ZIP」，再把生成的文件发给朋友。

**收到压缩包**　拖入 ZIP 或按 `Ctrl + I` 选择文件。核对封面、名称和张数后，点「导入所选」。同名系列会自动加上 `(2)` 等编号，保留原有系列。

<details>
<summary>查看导出界面和压缩包内容</summary>

<p align="center">
  <img src="./docs/images/share.png" width="440" alt="导出时可以搜索并勾选多个系列，底部显示已选系列和表情总数。">
</p>

压缩包保留封面、原文件名、图片和 GIF 动画。自定义关键词、收藏标记和最近使用记录留在本机。分享前请检查原文件名和图片元数据。[支持的 ZIP 结构与导入限制](./docs/guide.md#分享与导入)

</details>

## 自定义呼出快捷键

打开「… → 设置」，点 **录制快捷键**，按下喜欢的组合，例如 `Ctrl + Alt + Shift + K`。看到「快捷键可用」后点「保存设置」，以后用同一组键呼出或收起面板。

<p align="center">
  <img src="./docs/images/shortcut.png" width="548" alt="录制 Ctrl + Alt + Shift + K 后，设置页显示快捷键可用，保存后生效。">
</p>

录制时会检查面板命令、QQ 收藏辅助滚动和 Windows 已注册的全局快捷键，其他应用内部的快捷键可能无法检测。遇到冲突可以换一组，按 `Esc` 可取消录制。

如果启动时首选组合已被占用，程序会尝试备用组合。**把鼠标停在托盘图标上**就能看到实际生效的快捷键。[查看录制和冲突处理说明](./docs/guide.md#自定义呼出快捷键)

## 常用操作

| 在面板里想做什么 | 操作 |
| --- | --- |
| 呼出或收起面板 | 默认 `Ctrl + Alt + E`，可在设置里更改 |
| 搜表情、搜系列 | `Ctrl + F`、`Ctrl + G` |
| 全部、收藏、最近 | `Ctrl + 1`、`Ctrl + 2`、`Ctrl + 3` |
| 导入 QQ 收藏 | `Ctrl + Shift + I` |
| 打开「群友表情包」 | `Ctrl + J` |
| 新建、编辑系列 | `Ctrl + N`、`F2` |
| 下一套、上一套 | `Ctrl + Tab`、`Ctrl + Shift + Tab` |
| 收藏表情或置顶系列 | 用方向键选中表情或系列卡片后按 `Ctrl + D` |
| 调整缩略图大小 | 在表情区按住 `Ctrl`，滚动鼠标滚轮 |
| 导入、导出 ZIP | `Ctrl + I`、`Ctrl + E` |
| 手动刷新本地表情库 | `F5` |
| 打开设置 | `Ctrl + 逗号` |

**升级或换电脑时**，先在「…」里选「退出表情快发」，保留程序旁的 `data`（系列和原图）与 `数据`（设置、关键词、收藏和导入记录）两个文件夹。通过 `Ctrl + O` 添加的外部文件夹需要单独备份。[查看目录示例](./docs/guide.md#手动管理文件)

[常见问题](./docs/guide.md#常见问题) · [从源码构建](./docs/development.md) · [版本记录](https://github.com/1813644081/emoji-hub-for-qq/releases) · [反馈问题](https://github.com/1813644081/emoji-hub-for-qq/issues)
