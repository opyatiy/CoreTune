"""Regenerate the editable Bluetooth model directory. Only aliases and public model identifiers."""
from pathlib import Path
import json,sys,subprocess
root=Path(__file__).parent
repo=root/'PairFree'
assert subprocess.check_output(['git','-C',repo,'rev-parse','HEAD']).decode().strip()=='b105387648619880d4899e63553beef0595b3423'
p=repo/'data'
files=sorted(p.glob('*/devices.json'))+[p/f for f in ['oneplus/realme.json','sennheiser/gaia2.json','sennheiser/nautilus.json','moondrop/research/models.json','yandex/research/models.json']]
brands=dict(zip('1more apple baseus beyerdynamic bose cambridge dell earfun fairbuds huawei jabra jbl moondrop nothing oneplus pixel qcy samsung sennheiser skullcandy sony soundcore soundpeats yandex'.split(),'1MORE Apple Baseus beyerdynamic Bose Cambridge Dell EarFun Fairphone Huawei Jabra JBL Moondrop Nothing OnePlus Google QCY Samsung Sennheiser Skullcandy Sony Soundcore SOUNDPEATS Яндекс'.split()))
entries=[]
for f in files:
 obj=json.loads(f.read_text('utf-8'))
 key=f.relative_to(p).parts[0]
 for x in obj.get('devices',obj.get('products',obj.get('models'))):
  if x.get('hidden'):continue
  aliases=[]
  for field in ('names','aliases','alternate_names','bluetooth_names','model_numbers','codes'):
   for a in x.get(field,[]) or []:
    if isinstance(a,str) and a.strip():aliases.append(a.strip())
  title=x.get('name') or aliases[0]
  tag=brands[key]
  for candidate in ('Beats','HONOR','realme','OPPO','OnePlus','CMF','Powerbeats'):
   if title.lower().startswith(candidate.lower()):tag=candidate if candidate!='Powerbeats' else 'Beats'
  code=str(x.get('model') or x.get("product_id") or '')
  if key=='apple':code='PID '+code if code else ''
  if code and not code.startswith('PID '):aliases.append(code)
  aliases=list(dict.fromkeys(i for i in aliases if i.lower()!=title.lower() and len(i)<100))
  entries.append(dict(brand=tag,name=title,code=code,alias=aliases))
for brand,titles in {
 'Xiaomi':['Buds 3','Buds 3T Pro','Buds 4','Buds 4 Pro','Buds 5','Buds 5 Pro','Redmi Buds 3','Redmi Buds 3 Pro','Redmi Buds 4','Redmi Buds 4 Active','Redmi Buds 4 Lite','Redmi Buds 4 Pro','Redmi Buds 5','Redmi Buds 5 Pro','Redmi Buds 6','Redmi Buds 6 Lite','Redmi Buds 6 Play','Redmi Buds 6 Active','Redmi Buds 6 Pro','Redmi Buds Essential','Mi True Wireless Earphones 2 Basic'],
 'Marshall':['Major III Bluetooth','Major IV','Major V','Monitor II A.N.C.','Monitor III A.N.C.','Minor III','Minor IV','Motif A.N.C.','Motif II A.N.C.'],
 'Technics':['EAH-AZ40','EAH-AZ40M2','EAH-AZ60','EAH-AZ60M2','EAH-AZ80','EAH-AZ100'],
 'Shokz':['OpenRun','OpenRun Pro','OpenRun Pro 2','OpenFit','OpenFit 2','OpenSwim Pro'],
 'Logitech':['G PRO X Wireless','G PRO X 2 LIGHTSPEED','G435','G733','G535','G935'],
 'HyperX':['Cloud II Wireless','Cloud III Wireless','Cloud Alpha Wireless','Cloud Stinger 2 Wireless'],
 'SteelSeries':['Arctis Nova 7','Arctis Nova Pro Wireless','Arctis Nova 5','Arctis 7'],
 'Razer':['BlackShark V2 Pro','Barracuda X','Kraken V3 Pro'],
}.items():
 for model in titles:
  name=(brand+' '+model) if not model.startswith(('Redmi','Mi ')) else model
  entries.append(dict(brand=brand,name=name,code='',alias=[model] if model!=name and not model.startswith('Buds') else []))
entries.sort(key=lambda m:(m['brand'].lower(),m['name'].lower()))
out=Path(sys.argv[1]) if len(sys.argv)>1 else root.parent/'CoreTune'/'Catalog'
out.mkdir(parents=True,exist_ok=True)
(out/'Models.json').write_text('[\n'+',\n'.join(json.dumps(x,ensure_ascii=False,separators=(',',':')) for x in entries)+'\n]\n',encoding='utf-8')
print(len(entries),len(set((x['brand'],x['name']) for x in entries)),len(set(x['brand'] for x in entries)))

layouts={}
for x in json.loads((p/'soundcore/devices.json').read_text('utf8'))['devices']:
 code=x['model']
 if not code.startswith('A') or len(code)!=5 or code=='A3116' or not x.get('state'):continue
 pos=0
 offsets={}
 for pair in x['state']:
  if not isinstance(pair,list) or len(pair)!=2 or not isinstance(pair[1],int) or ':' in pair[0] or pair[1]<=0:break
  offsets[pair[0]]=pos
  pos+=pair[1]
 b=x.get('battery',{})
 if not b.get('earbuds') or b['earbuds']['offset']!=0:continue
 if offsets.get('dual_battery')==2:dual=True
 elif offsets.get('single_battery')==0:dual=False
 else:continue
 case=b.get('case') or {}
 at=offsets.get('case_battery',-1) if case.get('offset')==0 else -1
 mode=offsets.get('sound_modes',-1) if code in ('A3936','A3004') else -1
 layouts[code]=[int(dual),b['earbuds']['max'],at,case.get('max',0),mode]
(out/'Soundcore.json').write_text(json.dumps(layouts,indent=2)+'\n',encoding='utf8')
print(len(layouts),layouts['A3936'],layouts['A3004'])

harman={}
for x in json.loads((p/'jbl/devices.json').read_text('utf8'))['devices']:
 if x['family'] in ('direct','feature') and x.get('connect')=='BLE' and x.get('pids'):
  harman[x['name']]=[int(x.get('kind')=='headphones'),int(x.get('noise')=='modes' and x.get('modes')==['anc','ambient_aware','talk_thru']),*[int(pid,16) for pid in x['pids']]]
(out/'Jbl.json').write_text(json.dumps(harman,indent=2)+'\n',encoding='utf8')
print(len(harman),sum(x[1] for x in harman.values()))
