"""Build the offline numeric AutoEq bank from git blobs, without adding scripts from remote projects."""
import subprocess,json,re,gzip,sys,io,unicodedata
from pathlib import Path
from urllib.parse import unquote
root=Path(__file__).parent
repo=root/'AutoEq'
def git(*args,data=None):
 return subprocess.run(['git','-C',str(repo),*args],check=True,input=data,stdout=subprocess.PIPE).stdout
assert git('rev-parse','HEAD').decode().strip()=='7ae0f56d53074872b028649617a22bbb4232feb7'
items=[]
for l in git('ls-files','-s','-z','--','results/*FixedBandEQ.txt').decode().split('\0'):
 if not l:continue
 spec,f=l.split('\t',1)
 items.append((spec.split()[1],f))
stream=io.BytesIO(git('cat-file','--batch',data=''.join(h+'\n' for h,f in items).encode()))
best=set(unicodedata.normalize("NFC",unquote(m)) for m in re.findall(r'^\- \[.*?\]\(\./(.*)\)$',(repo/'results/README.md').read_text('utf8'),re.M))
data=[]
for h,path in items:
 size=int(stream.readline().split()[-1])
 t=stream.read(size).decode()
 stream.read(1)
 name=path.split('/')[-2]
 pre=float(re.search('Preamp: ([-0-9.]+)',t)[1])
 bands=[(int(f),float(g)) for f,g in re.findall(r'Fc (\d+) Hz Gain ([-0-9.]+) dB Q 1\.41',t)]
 if len(bands)!=10:raise Exception(path)
 row=[name,' / '.join(path.split('/')[1:-2]),round(pre*10),[round(g*10) for f,g in bands],unicodedata.normalize("NFC",'/'.join(path.split('/')[1:-1])) in best]
 data.append(row)
print(len(data),len(set(x[0] for x in data)),sum(1 for x in data if x[-1]),max(x[2] for x in data),min(x[2] for x in data),max(abs(v) for x in data for v in x[3]))
data.sort(key=lambda x:(x[0].lower(),not x[-1],x[1]))
out=Path(sys.argv[1]) if len(sys.argv)>1 else root.parent/'CoreTune'/'Catalog'
out.mkdir(parents=True,exist_ok=True)
(out/'AutoEq.json').write_text('[\n'+',\n'.join(json.dumps(x,ensure_ascii=False,separators=(',',':')) for x in data)+'\n]\n',encoding='utf-8')
