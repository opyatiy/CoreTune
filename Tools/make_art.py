"""Assemble the offline artwork index. The SVG assets are copied verbatim."""
import re, json, shutil, sys, subprocess
from pathlib import Path
from collections import Counter
root=Path(__file__).parent
repo=root/'PairFree'
assert subprocess.check_output(['git','-C',repo,'rev-parse','HEAD']).decode().strip()=='b105387648619880d4899e63553beef0595b3423'
out=Path(sys.argv[1]) if len(sys.argv)>1 else root.parent/'CoreTune'
models=json.loads((out/'Catalog/Models.json').read_text('utf8'))
table=next(repo.glob('android/**/DeviceArtTable.kt')).read_text('utf8')
rows=re.findall(r'"([^"]+)" to DeviceArt\(R.drawable.device_(\w+?)_bud, (.*?)\)',table)
names={}; codes={}
for key,entry,_ in rows:
 (names if key==key.lower() else codes).setdefault(key,entry)
assets={}
for f in sorted(repo.glob('assets/devices/*/*/studio/bud.svg')):
 brand=f.parents[2].name
 key=('' if brand=='soundpeats' else brand+'_')+f.parents[1].name.replace('-','_')
 label=re.findall('aria-label="(.*?)"',f.read_text('utf8'))[0]
 assert key not in assets and re.fullmatch('[a-z0-9_]+',key)
 assets[key]=(f,'left earbud' in label.lower() or key=='generic')
assert all(v in assets for k,v,c in rows)
def lookup(m):
 n,b=m['name'],m['brand']
 for k in [n,b+' '+n,*m['alias'],m['code'],m['code'].removeprefix('PID ')]:
  if k.lower() in names:return names[k.lower()]
  if k in codes:return codes[k]
 return ''
def shape(m,key):
 n=m['name'].lower()
 brand=m['brand']
 k=key.lower()
 def has(r):return re.search(r,n)!=None
 def art(r):return re.search(r,k)!=None
 if k in ('apple_pill','h1','cambridge_melomania_x100','1more_nano','jabra_evolve2_buds','jabra_evolve_65t','jbl_bean','jbl_inear'):return 1
 if k in ('bose_soundsport','chasers'):return 15
 if k in ('oneplus_buds_pro','jbl_stem','oneplus_nord_buds_3','moondrop_space_travel_2'):return 4
 if k in {'samsung_core','samsung_fe','samsung_buds','apple_wingtip'}:return 0
 if k=='samsung_live':return 2
 if k=='apple_max':return 9
 if k in ('apple_pro','apple_classic','apple_open'):return 4 if k=='apple_pro' else 5
 if k.startswith('samsung_buds3') or k.startswith('samsung_buds4'):return 6
 if has('freeclip|aeroclip|crossky c|buds clip|airgo|earclip|ear clip|noraclip|bass bc|bowie mc|inspire xc|amiron zero|clip pro') or art('clip|uopen|c50i|bose_open'):return 14
 if has('openrun|openswim|runfree|neckband|dizo wireless|buds wireless|blue byrd|freelace|bt module|bowie u2|^p1|baseus p1|bowie p1') or art('neckband|bullets|freelace|enco_m$|^bose_qc30$|jbl_pace|jabra_.*[0-9]e$|cx_.*bt$|ie_80s'):return 15
 if has(r'openfit|freearc|freebuds sport|aerofit|freebuds open|eli sport|eli .*fit|bud[s]? fit|open ear|ear \(open\)|amiron 200|bass bf|bowie mf|s22ultra') or art('openjump|aerofit|openhook|hook|gofree|x20$|v[234]0i|push_.*(open|active|ultra)|wings|breezy|ear_open'):return 13
 if brand in ('Logitech','Razer','SteelSeries','HyperX') or has('headset|gaming|quantum|mmx |heroad|evolve|gh0[23]') or art('headset|plyr|slyr|gaming'):return 11
 if brand=='Marshall' and has('major|monitor'):return 10
 if art('apple_solo|jbl_onear|h30i|icon_|riff|headphone_1') or has('nothing headphone|aventho 100'):return 10
 if k in ('sony_xm5','sony_ch720','bose_nc700','apple_studio','sennheiser_momentum_4','sennheiser_momentum_5') or has('wh-1000xm[56]|space 2|q31i|amiron wireless|aventho|headphone pro|realme studio'):return 8
 if has('headphone|wave pro|freebuds studio|^edge|lagoon|amiron wireless|qcy h[234]|bowie *(h|d05|[13][05] max)|bass (bh|eh)|bowie mh|inspire xh|eh10|bh1|headphones|studi[o]|[ -]h[12](s| pro)?$|^wh-'):return 12
 if art('nothing_ear') or has('nothing ear|space travel|ultrasonic|golden ages|nekocake'):return 7
 if art('sony_wfxm|sony_c[57]|momentum_tw|bose_sport|lib3pro|sony_lb|pixel_|jabra_elite') or brand=='Technics' or has('free byrd|amiron 300|wm0|ma[12]0|sleep|alice|sparks|freebuds lite|redmi buds (3 pro|4$|4 active|6 play)'):return 3
 if art('apple_open|huawei_freebuds_[3456]$|open_stem|ear_stick') or has('airpods [1-5]|freebuds (3|4|5|6)$|freebuds (se|4e)|lipstick|buds 4 lite|redmi buds 3$|mi true wireless|airnora|minor |enc[o] air|w04|dizo buds p'):return 5
 if art('stem|oneplus_|pseries|earfun_air|cmf_buds|huawei_freebuds|qcy_melobuds|liberty|jbl_tour|skullcandy_(dime|indy|rail|smokin)|bose_qce|yandex|moondrop') or brand in ('realme','OPPO','OnePlus','Xiaomi','Яндекс','HONOR','CMF','Baseus','Huawei','Marshall') or has('buds2? pro 2|buds air|melobuds|ht[0-9]|liberty buds|amiron 100'):return 4
 if k in assets and not assets[k][1] and k!='generic':return 12
 return 1
# When PairFree has no drawing, group by physical form. This is not a hardware match.
fallback=['samsung_fe','samsung_buds2','samsung_live','sony_wfxm5','apple_pro','apple_open','samsung_buds3pro','nothing_ear','sony_xm5','apple_max','skullcandy_riff','jbl_headset','jbl_overear','apple_pbhook','sony_lbclip','sony_neckband']
index={}
for m in models:
 id=m['brand']+'|'+m['name']
 k=lookup(m)
 slot=shape(m,k)
 link=bool(k and not k.startswith('generic'))
 if not link:k=fallback[slot]
 if m['brand']=='Яндекс':k='yandex_yandex_drops'
 if m['brand']=='Skullcandy' and m['name'].startswith(('Terrain','Session')):k='generic_speaker'
 if k in ('soundcore_motion','generic_speaker','jbl_tx','jbl_glasses','jabra_speak2_75','dell_sl525') or 'soundcore frames' in m['name'].lower():slot=-1
 assert k in assets,k
 twin=assets[k][1]
 entry=[slot,k,twin,link]
 if id not in index or not index[id][3]:index[id]=entry
assert len(index)==1148
(out/'Art').mkdir(exist_ok=True)
for k,(f,twin) in assets.items():shutil.copyfile(f,out/'Art'/(k+'.svg'))
(out/'Catalog/Artwork.json').write_text(json.dumps(index,ensure_ascii=False,indent=1)+'\n',encoding='utf8')
print('Models',len(index),'indexed',sum(v[3] for v in index.values()),'shapes',len(assets),'in use',len(set(v[1] for v in index.values())),Counter(v[0] for v in index.values()))
