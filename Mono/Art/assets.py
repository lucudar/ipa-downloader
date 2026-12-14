"""Update the vendored artwork, fonts and icon subset. The build uses these files directly."""
import json
import re
from pathlib import Path
from shutil import copyfile
from sys import argv
from PIL import Image, ImageOps, ImageEnhance, ImageDraw, ImageFilter
import numpy as np

here = Path(__file__).parent
web = here.parent/'Web'
web.mkdir(exist_ok=True)
licenses = here.parent/'Notices'
licenses.mkdir(exist_ok=True)
node = Path(argv[1])
lucide = node/'lucide-static'
brands = node/'simple-icons'
inter = node/'@fontsource-variable/inter'
copyfile(lucide/'LICENSE',licenses/'Lucide.txt')
copyfile(brands/'LICENSE.md',licenses/'SimpleIcons.txt')
copyfile(inter/'LICENSE',licenses/'Inter.txt')
for lang in ['cyrillic','latin']:
    copyfile(inter/'files'/f'inter-{lang}-wght-normal.woff2',web/f'{lang}.woff2')

icons = '''layout-grid panel-left heart smartphone settings download arrow-down-to-line
    cloud-download folder-open folder-plus folder clock-3 sun moon x minus square copy
    settings-2 chevron-right chevron-down chevron-left chevrons-up-down search check
    arrow-right arrow-left external-link list arrow-up-down arrows-up-from-line
    plus circle-x package-open link-2 archive file-box files loader-circle circle-alert
    keyboard monitor circle-check user-round log-in hard-drive rotate-cw refresh-cw
    info terminal book-open laptop-minimal smartphone-charging sliders-horizontal
    ellipsis list-filter trash-2 file-up circle-arrow-down circle-help globe store
    history arrow-up-right scan-search folder-down usb panel-left-open'''.split()
marks = '''telegram spotify openai youtube instagram discord whatsapp tiktok pinterest reddit
    twitch x facebook vk threads snapchat googlechrome firefox googlegemini claude dropbox
    google googledrive gmail shazam viber signal steam strava duolingo zoom youtubeMusic
    googlemaps googlephotos apple youtubeKids adobe adobelightroom adobephotoshop
    adobeacrobatreader roblox playstation adidas alldebrid line amazonprime primevideo
    aliexpress messenger nike wireguard openvpn vlc vsco wechat linkedin googledocs
    perplexity googlesheets googlemeet zoom googletranslate amazons3 1password amul
    cplusplus huawei xiaomi samsung xcode capcut'''.lower().split()
symbols = {}
for group,names in [(lucide,icons),(brands,marks)]:
    for name in names:
        src = group/'icons'/f'{name}.svg'
        if not src.exists() and group == brands: continue
        text=src.read_text('utf-8')
        text=re.search(r'<svg[^>]*>(.*)</svg>',text,re.S)[1]
        key = 'twitter-x' if name == 'x' and group == brands else name
        symbols[key]=re.sub(r'\s+',' ',re.sub('<title>.*?</title>','',text)).strip()
(web/'icons.js').write_text('const symbols = '+json.dumps(symbols,ensure_ascii=False,indent=1)+';\n',encoding='utf-8')

stack = Image.open(here/'stack.png').convert('RGBA')
rgb = stack.convert('L').point(lambda i: np.clip((i-23)*1.152,0,255))
mono = Image.merge('RGBA',[rgb,rgb,rgb,stack.getchannel('A')])
mono = mono.crop(mono.getbbox())
mono.thumbnail((750,750),Image.Resampling.LANCZOS)
mono.save(web/'stack.webp',quality=96,method=6)
icon=Image.new('RGBA',(768,768))
icon.paste(mono,((768-mono.width)//2,(768-mono.height)//2))
icon.save(here.parent/'Mono.ico',sizes=[(x,x) for x in [16,20,24,32,40,48,64,96,128,256]])

# A softly lit wave seen through a bank of cylindrical glass lenses.
def flutes():
    y,x=np.mgrid[-.5:.5:840j, -1:1:1680j]
    col=(x+.348)*17.2
    u=col-np.floor(col)
    d=u*2-1
    refracted=x-(d*.041+.082*d**5)
    bend=y+d**2*.035+np.sin(x*2.48)*.045
    def source(X,Y):
        slope=np.sin(3.4*X-1.12)*.178+.044
        return (124*np.exp(-((Y-slope)*5.1)**2)+95*np.exp(-((Y-slope+.05)*9)**2)
               +44*np.exp(-((Y-slope-.18)*3.2)**2))*(.62+.32*np.cos(4.9*X-1.8))
    v=source(refracted,bend)
    v+=42*np.exp(-((refracted-.82)*4)**2-((y+.22)*3.8)**2)
    v*=.83+.24*d-.21*d**4
    v+=np.maximum(0,d-.75)**2*390+np.exp(-((d+.78)*17)**2)*8
    v*=np.clip(1.25-abs(y)*1.55,.22,1)
    v+=np.random.default_rng(9).normal(0,1.18,x.shape)
    Image.fromarray(np.uint8(np.clip(v,0,255))).save(web/'fluted.webp',quality=92,method=6)

flutes()
