// SF3-C2 qrsurvey: a small QR Code encoder (ISO 18004: byte mode, error correction level L, versions 1 to 6 = up to 134 bytes) for the room survey cards.
// No package may be added to the prototype (CLAUDE.md), so the card draws its own code. Pure and deterministic; the mask is picked by the standard penalty rules.
// Checked in tests/stream-sf3-qrsurvey.mjs against an independent decoder (format bits, unmask, de-interleave, Reed-Solomon syndromes, byte-mode parse) and against the
// known codewords of the worked example in the standard's tutorials. NOT scanned with a phone camera in the lane (listed in the DONE file).

/** [total codewords, data codewords, EC codewords per block, blocks, alignment centre] for level L, versions 1..6. */
const VERSIONS:[number,number,number,number,number][]=[[26,19,7,1,0],[44,34,10,1,18],[70,55,15,1,22],[100,80,20,1,26],[134,108,26,1,30],[172,136,18,2,34]];
export const QR_MAX_BYTES=134;

const EXP=new Array<number>(512),LOG=new Array<number>(256);
(()=>{let x=1;for(let i=0;i<255;i++){EXP[i]=x;LOG[x]=i;x<<=1;if(x&0x100)x^=0x11d;}for(let i=255;i<512;i++)EXP[i]=EXP[i-255];})();
const mul=(a:number,b:number)=>a&&b?EXP[LOG[a]+LOG[b]]:0;

/** Reed-Solomon remainder of `data` for `n` check codewords (generator (x-a^0)...(x-a^(n-1))). */
export function qrReedSolomon(data:number[],n:number):number[]{
  let gen=[1];
  for(let i=0;i<n;i++){const next=new Array(gen.length+1).fill(0);for(let j=0;j<gen.length;j++){next[j]^=gen[j];next[j+1]^=mul(gen[j],EXP[i]);}gen=next;}
  const rem=new Array(n).fill(0);
  for(const b of data){const f=b^rem[0];rem.shift();rem.push(0);if(f)for(let i=0;i<n;i++)rem[i]^=mul(gen[i+1],f);}
  return rem;
}

/** The 15 format bits of level L with `mask` (BCH(15,5), xor 0x5412). */
export function qrFormatBits(mask:number):number{
  const data=(1<<3)|mask;let rem=data;
  for(let i=0;i<10;i++)rem=(rem<<1)^((rem>>>9)*0x537);
  return ((data<<10)|rem)^0x5412;
}

const bit=(n:number,i:number)=>((n>>>i)&1)!==0;

/** Codewords (data + EC, interleaved) of `bytes` for the version. */
export function qrCodewords(bytes:number[],version:number):number[]{
  const [total,dataCw,ecPer,blocks]=VERSIONS[version-1];
  const bits:number[]=[];const push=(v:number,len:number)=>{for(let i=len-1;i>=0;i--)bits.push((v>>>i)&1);};
  push(4,4);push(bytes.length,8);for(const b of bytes)push(b,8);
  const cap=dataCw*8;for(let i=0;i<4&&bits.length<cap;i++)bits.push(0);
  while(bits.length%8)bits.push(0);
  const data:number[]=[];for(let i=0;i<bits.length;i+=8){let v=0;for(let j=0;j<8;j++)v=v<<1|bits[i+j];data.push(v);}
  for(let pad=0xec;data.length<dataCw;pad^=0xec^0x11)data.push(pad);
  const per=dataCw/blocks,dataBlocks:number[][]=[],ecBlocks:number[][]=[];
  for(let b=0;b<blocks;b++){const d=data.slice(b*per,(b+1)*per);dataBlocks.push(d);ecBlocks.push(qrReedSolomon(d,ecPer));}
  const out:number[]=[];
  for(let i=0;i<per;i++)for(const d of dataBlocks)out.push(d[i]);
  for(let i=0;i<ecPer;i++)for(const e of ecBlocks)out.push(e[i]);
  if(out.length!==total)throw new Error('qr: codeword count');
  return out;
}

const MASKS:((r:number,c:number)=>boolean)[]=[
  (r,c)=>(r+c)%2===0,(r)=>r%2===0,(_r,c)=>c%3===0,(r,c)=>(r+c)%3===0,(r,c)=>(Math.floor(r/2)+Math.floor(c/3))%2===0,
  (r,c)=>(r*c)%2+(r*c)%3===0,(r,c)=>((r*c)%2+(r*c)%3)%2===0,(r,c)=>((r+c)%2+(r*c)%3)%2===0];
export const qrMaskFn=(m:number)=>MASKS[m];

function penalty(m:boolean[][]):number{
  const n=m.length;let p=0;
  const line=(get:(i:number)=>boolean)=>{let run=1,s=0;for(let i=1;i<n;i++){if(get(i)===get(i-1)){run++;if(run===5)s+=3;else if(run>5)s++;}else run=1;}return s;};
  for(let i=0;i<n;i++){p+=line(j=>m[i][j]);p+=line(j=>m[j][i]);}
  for(let r=0;r<n-1;r++)for(let c=0;c<n-1;c++){const v=m[r][c];if(v===m[r][c+1]&&v===m[r+1][c]&&v===m[r+1][c+1])p+=3;}
  const pat=[true,false,true,true,true,false,true,false,false,false,false],rev=[...pat].reverse();
  const finder=(get:(i:number)=>boolean)=>{let s=0;for(let i=0;i+11<=n;i++){let a=true,b=true;for(let k=0;k<11;k++){const v=get(i+k);if(v!==pat[k])a=false;if(v!==rev[k])b=false;}if(a)s+=40;if(b)s+=40;}return s;};
  for(let i=0;i<n;i++){p+=finder(j=>m[i][j]);p+=finder(j=>m[j][i]);}
  let dark=0;for(const row of m)for(const v of row)if(v)dark++;
  p+=Math.floor(Math.abs(dark*20-n*n*10)/(n*n))*10;
  return p;
}

/** The QR matrix (true = dark) of `text` (UTF-8, at most 134 bytes). Throws for a longer text. */
export function qrEncode(text:string):boolean[][]{
  const bytes=Array.from(new TextEncoder().encode(text));
  if(bytes.length>QR_MAX_BYTES)throw new Error(`qr: ${bytes.length} bytes is more than ${QR_MAX_BYTES}`);
  let version=1;while(version<6&&bytes.length>VERSIONS[version-1][1]-2)version++;
  const size=17+4*version;
  const mod:boolean[][]=Array.from({length:size},()=>new Array(size).fill(false));
  const fn:boolean[][]=Array.from({length:size},()=>new Array(size).fill(false));
  const setF=(x:number,y:number,dark:boolean)=>{if(x<0||y<0||x>=size||y>=size)return;mod[y][x]=dark;fn[y][x]=true;};
  for(let i=0;i<size;i++){setF(6,i,i%2===0);setF(i,6,i%2===0);}
  const finder=(cx:number,cy:number)=>{for(let dy=-4;dy<=4;dy++)for(let dx=-4;dx<=4;dx++){const d=Math.max(Math.abs(dx),Math.abs(dy));setF(cx+dx,cy+dy,d!==2&&d!==4);}};
  finder(3,3);finder(size-4,3);finder(3,size-4);
  const ac=VERSIONS[version-1][4];
  if(ac)for(let dy=-2;dy<=2;dy++)for(let dx=-2;dx<=2;dx++)setF(ac+dx,ac+dy,Math.max(Math.abs(dx),Math.abs(dy))!==1);
  const drawFormat=(mask:number)=>{
    const b=qrFormatBits(mask);
    for(let i=0;i<=5;i++)setF(8,i,bit(b,i));setF(8,7,bit(b,6));setF(8,8,bit(b,7));setF(7,8,bit(b,8));for(let i=9;i<15;i++)setF(14-i,8,bit(b,i));
    for(let i=0;i<8;i++)setF(size-1-i,8,bit(b,i));for(let i=8;i<15;i++)setF(8,size-15+i,bit(b,i));
    setF(8,size-8,true);
  };
  drawFormat(0); // reserves the format modules
  const cw=qrCodewords(bytes,version);
  let i=0;
  for(let right=size-1;right>=1;right-=2){
    if(right===6)right=5;
    for(let vert=0;vert<size;vert++)for(let j=0;j<2;j++){
      const x=right-j,upward=((right+1)&2)===0,y=upward?size-1-vert:vert;
      if(!fn[y][x]&&i<cw.length*8){mod[y][x]=bit(cw[i>>>3],7-(i&7));i++;}
    }
  }
  let best=-1,bestScore=Infinity,bestMods:boolean[][]=mod;
  for(let mask=0;mask<8;mask++){
    const t=mod.map(r=>[...r]);
    for(let y=0;y<size;y++)for(let x=0;x<size;x++)if(!fn[y][x]&&MASKS[mask](y,x))t[y][x]=!t[y][x];
    const saved=mod.map(r=>[...r]);
    for(let y=0;y<size;y++)for(let x=0;x<size;x++)mod[y][x]=t[y][x];
    drawFormat(mask);
    const score=penalty(mod);
    if(score<bestScore){bestScore=score;best=mask;bestMods=mod.map(r=>[...r]);}
    for(let y=0;y<size;y++)for(let x=0;x<size;x++)mod[y][x]=saved[y][x];
  }
  void best;
  return bestMods;
}

/** SVG of the matrix with a 4-module quiet zone (dark modules as one path). */
export function qrSvg(text:string,px=200):string{
  const m=qrEncode(text),n=m.length,q=4;let d='';
  for(let y=0;y<n;y++)for(let x=0;x<n;x++)if(m[y][x])d+=`M${x+q} ${y+q}h1v1h-1z`;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${n+2*q} ${n+2*q}" width="${px}" height="${px}" shape-rendering="crispEdges" role="img" aria-label="QR code"><rect width="100%" height="100%" fill="white"/><path d="${d}" fill="black"/></svg>`;
}
