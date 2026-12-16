const Drawings=(()=>{
 const local=['@@BLACK@@','@@WHITE@@']
 const atlas=new Image(),memo=new Map(),lines=new Map()
 let network=null
 let data=null,latest=null,piece=null,ready=false
 const forms=['С крылышками','Внутриканальные','Бобы','Круглые','С короткой ножкой','Вкладыши','С гранёной ножкой','Прозрачные','Минималистичные','Сетчатое оголовье','Накладные','Игровые','Полноразмерные','Спортивные','Клипсы','С дужкой']
 function init(payload){
    data=payload
    for(const [name,paths] of Object.entries(payload.icons||{}))lines.set(name,paths)
    atlas.onload=()=>{ready=true;if(latest)display(latest);if(typeof afterAtlas==='function')afterAtlas()}
    atlas.onerror=()=>{if(latest)display(latest)}
    atlas.src=payload.atlas
 }
 function receive(e){
    if(e.netArt){network=e.netArt;if(latest)display(latest);return true}
    if(e.artwork){init(e.artwork);return true}
    if(e.artPiece){piece=e.artPiece;lines.set(piece.name,piece.lines);return true}
    return false
 }
 function canvas(w,h){let c=document.createElement('canvas');c.width=w;c.height=h;return c}
 function remember(key,draw){
    if(memo.has(key))return memo.get(key)
    let src=draw()
    if(memo.size>=60)memo.delete(memo.keys().next().value)
    memo.set(key,src);return src
 }
 const rgb=hex=>[1,3,5].map(i=>parseInt(hex.slice(i,i+2),16))
 // Material shades use the same normalized gray atlas on both surfaces.
 function render(slot,hex,small=false){
    if(!ready||slot<0||slot>=16)return ''
    return remember([slot,hex,small].join('.'),()=>{
       const cols=[0,315,628,935,1254],rows=[0,291,593,942,1254]
       let x=slot%4,y=Math.floor(slot/4)
       let w=cols[x+1]-cols[x],h=rows[y+1]-rows[y]
       let out=canvas(small?116:400,small?92:318),ctx=out.getContext('2d',{willReadFrequently:true})
       let scale=Math.min(out.width/w,out.height/h)
       if(slot<4||slot>=4&&slot<=7&&slot!==5)scale=Math.min(out.width/w,out.height/(h*.78))
       ctx.imageSmoothingQuality='high'
       ctx.drawImage(atlas,cols[x],rows[y],w,h,(out.width-w*scale)/2,(out.height-h*scale)/2,w*scale,h*scale)
       if(hex){
          let frame=ctx.getImageData(0,0,out.width,out.height),p=frame.data,base=rgb(hex)
          let lut=Array.from({length:256},(_,value)=>{
             let v=value/255,shine=Math.pow(v,9),weight=Math.pow(v,1.12)
             return base.map(n=>Math.min(255,(n*1.03+16)*weight*(1-shine)+shine*254+v*5))
          })
          for(let i=0;i<p.length;i+=4)if(p[i+3]){
             const shade=lut[Math.round(.25*p[i]+.65*p[i+1]+.1*p[i+2])]
             p[i]=shade[0];p[i+1]=shade[1];p[i+2]=shade[2]
          }
          ctx.putImageData(frame,0,0)
       }
       return out.toDataURL()
    })
 }
 function sketch(d,hex){
    if(!lines.has(d.drawing))return ''
    return remember('line.'+d.drawing+hex,()=>{
       const out=canvas(480,350),ctx=out.getContext('2d')
       const base=rgb(hex||'#a9b5c3'),tone=(a,b)=>'rgb('+base.map(v=>Math.max(0,Math.min(255,v*a+b))).join(',')+')'
       const paths=lines.get(d.drawing)
       function one(left){
          ctx.save();ctx.translate(d.twin?left?120:360:240,d.twin?left?186:164:175)
          let k=d.twin?2.45:3.56;ctx.scale(left?k:-k,k);ctx.translate(-48,-48)
          ctx.lineJoin=ctx.lineCap='round'
          const metal=ctx.createLinearGradient(18,0,68,93)
          ;[[0,tone(.6,35)],[.18,tone(.9,72)],[.33,tone(1,8)],[.61,tone(.72,2)],[.85,tone(.36,6)],[1,tone(.75,19)]].forEach(([p,c])=>metal.addColorStop(p,c))
          for(const [cmd,fill,stroke] of paths){
             let line=new Path2D(cmd)
             if(fill!=='none'){ctx.fillStyle=fill==='#E6A23C'?'#19202a':fill==='#1F2328'?tone(.45,3):metal;ctx.fill(line,'evenodd')}
             if(stroke!=='none'){ctx.lineWidth=1.15;ctx.strokeStyle=stroke==='#E6A23C'?'#74d9c7':tone(.45,125);ctx.stroke(line)}
          }
          ctx.restore()
       }
       one(true);if(d.twin)one(false)
       return out.toDataURL()
    })
 }
 function custom(v){return piece&&piece.pair===v.pair&&piece.file===v.custom?piece.custom:''}
 function online(v,pref,trial=null){
    if(pref.style!=='auto'||pref.form>=0||pref.web===false)return null
    const hex=pref.tint||v.detected?.hex||''
    return [trial,network].find(p=>p&&p.pair===v.pair&&p.id===v.id&&p.hex===hex)
 }
 function view(v,pref,upload='',trial=null){
    const d=v.design||{},chosen=pref.tint||v.detected?.hex||'',file=upload||custom(v)
    let useLocal=v.localPhoto&&pref.style==='auto'&&pref.form<0&&(chosen===data?.colors.black.hex||chosen===data?.colors.white.hex)
    let src='',kind='',own=false
    if(pref.style==='custom'&&file){src=file;kind='Своё фото';own=true}
    const native=useLocal?local[chosen===data?.colors.white.hex?1:0]:'',net=online(v,pref,trial)
    if(native&&!pref.preferWeb){src=native;kind='Из приложения Samsung'}
    if(!src&&net?.src){src=net.src;kind='Фото · '+net.source.replace(/^www\./,'')+(net.shade?' · '+net.shade:'')}
    if(!src&&native){src=native;kind='Из приложения Samsung'}
    const slot=pref.form>=0?pref.form:d.slot
    if(!src&&(pref.style==='line'||slot<0)){src=sketch(d,chosen);kind=d.mapped?'Контур модели или серии':'Похожая форма'}
    if(!src){src=render(slot,chosen);kind='Иллюстрация · '+(forms[slot]||'По форме')}
    if(!src)src=sketch(d,chosen)
    return {src,kind,own,slot}
 }
 function position(img,pref,own){
    img.style.transform=own?'translate('+pref.x+'%, '+pref.y+'%) scale('+(pref.zoom/100)+')':''
 }
 function put(img,v,pref,upload='',trial=null){
    let r=view(v,pref,upload,trial)
    if(r.src&&img.getAttribute('src')!==r.src)img.src=r.src
    if(!r.src)img.removeAttribute('src')
    img.hidden=!r.src;img.alt=v.name;position(img,pref,r.own)
    return r
 }
 function display(m){
    latest=m
    const u=m.lab.universal,v=u?.visual
    if(!v||!data)return
    const img=$('product')||$('art'),r=put(img,v,u.audio.art)
    if($('photo')){
       document.body.classList.toggle('hasArt',!!r.src)
       $('photo').hidden=!r.src;$('fallback').toggleAttribute('hidden',!!r.src)
       $('photo').title=v.name+' · '+r.kind+' · Изменить изображение'
       $('photo').classList.toggle('userPicture',r.own)
       if(typeof updateLook==='function')updateLook(m,r)
    }
 }
 function catalogView(id,tint){
    const d=data?.index?.[id];if(!d||!ready)return ''
    return d.slot<0?sketch(d,tint):render(d.slot,tint)
 }
 function thumbnail(id,el){
    const d=data?.index?.[id];if(!d||!ready)return
    const src=d.slot<0?sketch(d,''):render(d.slot,'',true);if(!src)return
    el.src=src;el.hidden=false;el.title=d.slot<0?'Контур устройства':'Иллюстрация · '+forms[d.slot]
 }
 return {receive,display,online,put,custom,view,render,forms,catalogView,thumbnail,get palette(){return data?.colors||{}},get ready(){return ready}}
})()
