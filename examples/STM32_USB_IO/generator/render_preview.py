import json,sys
from PIL import Image, ImageDraw, ImageFont
d=json.load(open(sys.argv[1]))['Board']; S=8
W,H=d['Width'],d['Height']
img=Image.new('RGB',(int(W*S)+20,int(H*S)+20),(20,20,20)); g=ImageDraw.Draw(img)
T=lambda x,y:(10+x*S,10+y*S)
f=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',11)
g.rectangle([T(0,0),T(W,H)],outline=(200,200,0))
def rot(x,y,r):
    r%=360
    return {0:(x,y),90:(-y,x),180:(-x,-y),270:(y,-x)}[r]
for t in d['Tracks']:
    c=(200,60,60) if t['Layer']==0 else (60,90,220)
    g.line([T(t['X1'],t['Y1']),T(t['X2'],t['Y2'])],fill=c,width=max(1,int(t['W']*S)))
for c in d['Components']:
    fp=c['Fp']
    for p in fp['Pads']:
        x,y=rot(p['X'],p['Y'],c['Rot']); w,h=(p['W'],p['H']) if c['Rot']%180==0 else (p['H'],p['W'])
        X,Y=c['X']+x,c['Y']+y
        col=(230,180,60) if p['Drill']==0 or p['W']>p['Drill'] else (120,120,120)
        g.rectangle([T(X-w/2,Y-h/2),T(X+w/2,Y+h/2)],fill=col)
    for s in fp['Silk']:
        a=rot(s[0],s[1],c['Rot']);b=rot(s[2],s[3],c['Rot'])
        g.line([T(c['X']+a[0],c['Y']+a[1]),T(c['X']+b[0],c['Y']+b[1])],fill=(240,240,240))
    g.text(T(c['X'],c['Y']),c['Ref'],fill=(255,255,255),font=f,anchor='mm')
for v in d['Vias']:
    g.ellipse([T(v['X']-v['D']/2,v['Y']-v['D']/2),T(v['X']+v['D']/2,v['Y']+v['D']/2)],fill=(200,200,200))
img.save(sys.argv[2])
