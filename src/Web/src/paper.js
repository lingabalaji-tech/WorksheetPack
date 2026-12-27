// Sumkit release 4 drawing code adapted to the current API's question order.
const recipeLabels={mental:'Mental maths', arithmetic:'Times tables', fractions:'Fractions', money:'Money', time:'Time', words:'Maths stories', mixed:'Mixed maths'};
const response=q=>String(q.answer);
export function layout(recipe,items,title=''){
  const parts=['arithmetic','fractions','stories','mental','money','time'].flatMap(k=>Array(recipe[k]).fill(k==='stories'?'words':k));
  const list=items.map((q,i)=>({...q,part:parts[i],table:recipe.table,focus:parts[i]==='time'?'Answer in minutes.':'Find the fraction.'}));
  const topic=new Set(parts).size===1?parts[0]:'mixed';
  const instruction={mental:'Solve mentally. Fill in any missing numbers.',arithmetic:'Solve the following problems.',fractions:'Find the fraction of each quantity.',money:'Write your answers in rupees.',time:'Give each answer in minutes.',words:'Read each story and solve the word problem.',mixed:'Work through each section in order.'}[topic];
  const settings={...recipe,topic,title:title||recipeLabels[topic],instruction};
  const pages=[];
  if(topic==='mixed' && list.length) return {settings,pages:mixedPages(list)};
  const size=['words','money','time'].includes(topic)?8:20;
  for(let i=0;i<list.length;i+=size)pages.push({list:list.slice(i,i+size)});
  return {settings,pages};
}
function mixedPages(list){

  const rows=[];
  for(let i=0;i<list.length;){
    const q=list[i],full=['words','money','time'].includes(q.part);
    const n=!full&&list[i+1]?.part===q.part?2:1;
    rows.push({part:q.part,start:i,items:list.slice(i,i+n),height:full?96:q.clock!==undefined?116:q.bar?60:48});
    i+=n
  }
  const pages=[];
  for(const row of rows){
    let page=pages.at(-1);
    const header=!page||page.rows.at(-1).part!==row.part;
    if(!page||page.height+row.height+(header?29:0)>610){
      page={rows:[],list:[],height:0};pages.push(page)
    }
    row.header=header||!page.rows.length;
    page.rows.push(row);page.height+=row.height+(row.header?29:0);page.list.push(...row.items)
  }
  return pages
}
function drawMixed(c,page,key,text,line,pill){
  let y=248;
  const gap=Math.min(15,(610-page.height)/page.rows.length);
  for(const row of page.rows){
    const q=row.items[0];
    if(row.header){
      const hints={mental:'Fill in each answer.',arithmetic:q.table?'Table of '+q.table:q.focus,fractions:q.bar?'What fraction is shaded?':q.focus,money:'Answer in rupees.',time:q.clock!==undefined?'Write each time.':q.focus,words:'Solve each word problem.'};
      pill(40,y,580,26,6,'#f1eeff');
      text(recipeLabels[q.part],50,y+14,15,'#5433ad');
      text(hints[q.part],610,y+14,14,'#55546e',400,'right',365);
      y+=29
    }
    const mid=y+(row.height+gap)/2;
    row.items.forEach((v,k)=>{
      const x=40+295*k;
      text((row.start+k+1)+'.',x+4,mid,15,'#643fe0');
      if(['money','words'].includes(v.part)){
        const lines=[''];c.font='400 15.5px DM';
        for(const word of v.prompt.split(' ')){
          const a=lines.at(-1),next=a?a+' '+word:word;
          if(c.measureText(next).width>420)lines.push(word);else lines[lines.length-1]=next
        }
        lines.forEach((l,j)=>text(l,x+35,mid+(j-(lines.length-1)/2)*18.5,15.5,'#24223c',400,'left',422));
        if(key)text(response(v),557,mid,17,'#603fca',700,'center',119);
        else{if(v.unit==='₹')text('₹',509,mid,16);line(525,mid+9,610,mid+9,'#80849c',1.25)}
      }else{
        text(v.prompt,x+34,mid,19,'#20223b',700,'left',152,'Nunito');
        if(key)text(response(v),x+233,mid,19,'#643fe0',700,'center',84);
        else line(x+196,mid+10,x+270,mid+10,'#84859e',1.3)
      }
    });
    y+=row.height+gap;
  }
}



// paper.js
// All coordinates use the same A4 drawing space for preview, print and PDF.
function pencil(c) {
  c.save(); c.translate(523,83); c.rotate(.35);
  const ink='#262343';
  function shape(d,fill,stroke=ink,w=2.6){
    const p=new Path2D(d);c.lineWidth=w;c.lineJoin='round';c.lineCap='round';
    if(fill){c.fillStyle=fill;c.fill(p)}
    if(stroke){c.strokeStyle=stroke;c.stroke(p)}
  }
  shape('M-59 35 Q-100 48 -84 21 C-71 1 -52 42 -96 49 Q-114 53 -122 47',null,'#8f7ae5',1.9);
  shape('M-8 23 Q-10 47 -28 48 M11 23 Q25 31 27 44',null,ink,3.4);
  shape('M-21 50Q-36 58 -37 44Q-38 35 -30 38Z M26 40Q41 39 39 46Q37 51 24 48Z','#7350e8');
  shape('M-21 -36V-52Q-20 -60 -12 -60H10Q19 -60 19 -51V-34Z','#ff8e9d');
  shape('M-14 -51Q-14 -55 -8 -55H-2',null,'#ffdbdc',3.1);
  shape('M-21 -30H19V23L-1 55L-21 23Z','#ffe2b8');
  shape('M-21 -30H19V23Q13 15 7 23Q0 14 -8 23Q-15 15 -21 23Z','#ffcf35');
  shape('M10 -29H17.7V20Q14 16 10 19Z','#ffac29',null);
  shape('M-14 -23V-12',null,'#fff1a0',4);
  shape('M-23 -40H21V-29H-23Z','#aca4f6');
  shape('M-18 -35H-9',null,'#efe9ff',3);
  shape('M-7 46L-1 55L5 46Z',ink);
  shape('M-21 6Q-36 19 -47 5 M19 4Q40 7 40 -16',null,ink,3);
  shape('M-46 7Q-52 14 -58 8Q-62 4 -57 2Q-61 -6 -55 -6Q-49 -6 -47 0Q-43 -5 -40 -2Q-37 2 -46 7Z','white');
  shape('M34 -14Q26 -22 31 -24Q33 -26 36 -22Q31 -36 36 -36Q40 -36 41 -27Q44 -37 48 -34Q52 -31 47 -23Q55 -26 53 -19Q51 -11 40 -11Z','white');
  shape('M-10 -4v4 M8 -4v4',null,ink,4);
  shape('M-5 5Q-1 13 4 5Z',ink,ink,1.6);
  shape('M-16 4h4 M10 4h4',null,'#fa8a61',4);
  c.restore();
  c.save(); c.translate(523,83);
  shape('M-71 -45L-68 -29 M-78 -35L-61 -39',null,'#785ce9',4);
  shape('M74 -6L86 3 M76 4L85 -8',null,'#19b6a3',4);
  shape('M-44 -22Q-43 -14 -35 -13Q-43 -12 -44 -4Q-46 -12 -53 -13Q-45 -15 -44 -22Z','#ffce32',ink,1.8);
  shape('M55 19Q56 29 65 30Q56 31 55 40Q53 31 46 30Q54 29 55 19Z','#ffcb28',ink,1.8);
  shape('M-22 -53L-25 -61 M-29 -45L-39 -49 M79 -32l7 -5 M78 -45l1 -8',null,'#fa8865',3.5);
  shape('M-74 38l10 -3 M-60 47l8 -3',null,'#23ad99',3);
  c.restore();
}
export function draw(cvs,s,day,key,index,pages){
  const c=cvs.getContext('2d',{alpha:false});
  const width=660,h=width*297/210,ink='#212039',purple='#663fd9',grey='#5a5b73';
  c.setTransform(cvs.width/width,0,0,cvs.height/h,0,0);c.fillStyle='#fff';c.fillRect(0,0,width,h);
  function text(t,x,y,px,colour=ink,weight=700,align='left',max=590,font='DM'){
    c.fillStyle=colour;c.textAlign=align;c.textBaseline='middle';c.font=weight+' '+px+'px '+font;c.fillText(t,x,y,max);
  }
  function line(x,y,x2,y2,col='#b0b2c2',w=1){
    c.strokeStyle=col;c.lineWidth=w;c.beginPath();c.moveTo(x,y);c.lineTo(x2,y2);c.stroke()
  }
  const pill=(x,y,w,h,r,fill)=>{c.beginPath();c.roundRect(x,y,w,h,r);c.fillStyle=fill;c.fill()};
  pencil(c);
  pill(40,35,74,26,8,'#efebff'); text('DAY '+(day+1),77,49,14,purple,700,'center');
  text(s.brand||'Class '+s.grade+'   •   '+s.difficulty,127,49,15,grey,700,'left',258);
  const title=s.title;
  text(title,39,95,32,ink,700,'left',362,'Nunito');
  c.beginPath();c.moveTo(42,120);c.quadraticCurveTo(125,112,209,118);c.lineWidth=4.5;c.lineCap='round';c.strokeStyle='#ffcb3c';c.stroke();
  if(key){
    text('Answer key',40,162,19,purple);
    text('Class '+s.grade+'   •   '+s.difficulty,620,162,16,grey,700,'right');
  }else{
    text('Name',40,162,16);line(96,169,339,169);text('Date',376,162,16);line(423,169,620,169);
  }
  line(40,193,620,193,'#dddcec',1.4);
  text(key?'Check each answer below.':s.instruction,40,222,17,ink,700,'left',420);
  if(!key){text('Score',478,222,16,grey);line(530,229,575,229);text('/ '+pages[index].list.length,620,222,16,grey,700,'right')}
  const list=pages[index].list, wide=['words','money','time'].includes(s.topic), rows=wide?list.length:Math.ceil(list.length/2), step=610/rows;
  if(s.topic==='mixed')drawMixed(c,pages[index],key,text,line,pill);
  else list.forEach((q,i)=>{
    const x=wide||i%2===0?40:350,y=249+step*(.5+(wide?i:Math.floor(i/2)));
    pill(x,y-14,28,28,14,'#f0edff');text(i+1,x+14,y+1,15,purple,700,'center');
    if(wide){
      const lines=['']; c.font='400 16px DM';
      for(const word of q.prompt.split(' ')){
        const last=lines.length-1,str=(lines[last]+' '+word).trim();
        if(c.measureText(str).width>402)lines.push(word);else lines[last]=str;
      }
      lines.forEach((l,j)=>text(l,x+40,y+(j-(lines.length-1)/2)*19,16,ink,400,'left',405));
      if(key)text(response(q),557,y,17,purple,700,'center',117);
      else {if(q.unit==='₹')text('₹',504,y,17);line(521,y+10,616,y+10,'#888aa1',1.25)}
      if(i<list.length-1)line(40,y+step/2,620,y+step/2,'#e7e6ee');
    }else{
      text(q.prompt,x+43,y+1,s.grade>=5&&s.topic==='arithmetic'?18:22,ink,700,'left',144,'Nunito');
      if(key)text(response(q),x+228,y+1,20,purple,700,'center',86);
      else line(x+195,y+10,x+267,y+10,'#868ba2',1.35)
    }
  });
  line(40,875,620,875,'#dddcec');
  text('WorksheetPack',40,901,14,grey,700,'left',310);text('Class '+s.grade+'   •   Day '+(day+1)+' of '+s.days+(pages.length>1?'   •   Page '+(index+1)+'/'+pages.length:'')+(key?'   •   Answers':''),620,901,14,grey,400,'right');
  cvs.setAttribute('aria-label',title+', day '+(day+1)+'. '+s.instruction+' '+list.map((q,i)=>(i+1+(pages[index].rows?.[0].start||0))+'. '+q.prompt+(key?' = '+response(q):'')).join('. '));
}

export function pdfFile(pages,w,h){
  const chunks=[],offsets=[0];let length=0;
  function add(data){
    const bytes=typeof data==='string'?new TextEncoder().encode(data):data;
    chunks.push(bytes);length+=bytes.length;
  }
  function obj(n,body,stream){
    offsets[n]=length;add(n+' 0 obj\n'+body);
    if(stream){add('\nstream\n');add(stream);add('\nendstream')}
    add('\nendobj\n');
  }
  add('%PDF-1.4\n');obj(1,'<< /Type /Catalog /Pages 2 0 R >>');
  obj(2,'<< /Type /Pages /Count '+pages.length+' /Kids ['+pages.map((_,i)=>(i*3+3)+' 0 R').join(' ')+'] >>');
  pages.forEach((bytes,i)=>{
    let n=i*3+3;
    obj(n,'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.28 841.89] /Resources << /XObject << /Img '+(n+1)+' 0 R >> >> /Contents '+(n+2)+' 0 R >>');
    obj(n+1,'<< /Type /XObject /Subtype /Image /Width '+w+' /Height '+h+' /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length '+bytes.length+' >>',bytes);
    const op='q 595.28 0 0 841.89 0 0 cm /Img Do Q';
    obj(n+2,'<< /Length '+op.length+' >>',op);
  });
  const xref=length;add('xref\n0 '+offsets.length+'\n0000000000 65535 f \n');
  offsets.slice(1).forEach(n=>add(String(n).padStart(10,'0')+' 00000 n \n'));
  add('trailer\n<< /Size '+offsets.length+' /Root 1 0 R >>\nstartxref\n'+xref+'\n%%EOF\n');
  return new Blob(chunks,{type:'application/pdf'});
}
