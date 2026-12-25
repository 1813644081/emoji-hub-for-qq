const fs=require('fs'),{Resvg}=require('@resvg/resvg-js');
const sizes=[16,24,32,48,64,96,128,256],head=Buffer.alloc(6+sizes.length*16);
head.writeUInt16LE(1,2);head.writeUInt16LE(sizes.length,4);
let pos=head.length;const imgs=sizes.map((s,i)=>{
 const png=new Resvg(fs.readFileSync('icon.svg','utf8').trim(),{fitTo:{mode:'width',value:s}}).render().asPng();
 const d=6+16*i; head[d]=head[d+1]=s%256;head.writeUInt16LE(1,d+4);head.writeUInt16LE(32,d+6);
 head.writeUInt32LE(png.length,d+8);head.writeUInt32LE(pos,d+12);pos+=png.length;return png
});fs.writeFileSync('icon.ico',Buffer.concat([head,...imgs]));fs.writeFileSync('logo.png',imgs[6]);
