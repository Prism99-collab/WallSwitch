from PIL import Image,ImageDraw
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
import numpy as np
for w in (500,750):
 f=instantiateVariableFont(TTFont('Tools/Manrope.ttf'),{'wght':w})
 for n in f['name'].names:
  if n.nameID in [1,4,6,16]: n.string=('WSManrope'+str(w)).encode(n.getEncoding())
 f.save(f'Assets/M{w}.ttf')
i=Image.new('RGBA',(256,256))
d=ImageDraw.Draw(i)
d.rounded_rectangle((0,0,255,255),60,'#BCA6FF')
d.polygon([(28,173),(94,67),(128,120),(160,67),(228,173),(168,173),(160,159),(127,209),(94,156),(84,173)],'#191722')
i.save('Assets/app.ico',sizes=[(s,s) for s in (16,32,48,64,128,256)])
W,H=3840,2160
x=np.arange(W)/W
for j,(name,pal) in enumerate([
 ('Ember Ridge','67457a f78a76 ffd898 ea8064 c45351 923750 562942 301f37 171628'),
 ('Blue Hour','152542 517bbd d2dcff 829edf 506fa0 344881 1e325c 151f41 0b1121'),
 ('Jade Valley','447575 9ccac0 fff2c0 85b5a1 569a8a 357373 235058 16383e 0c2429'),
 ('Orchid Haze','3f306e bc86de ffccb9 d78fbc a562a5 774994 472e71 291e48 150f28')]):
 rng=np.random.default_rng(85+j)
 c=np.array([list(bytes.fromhex(k)) for k in pal.split()])
 sx=[.64,.32,.55,.72][j]
 ridges=[]
 for k in range(6):
  r=.55+.077*k+(.16+.05*k)*(x-.5)*(-1)**k
  for m in range(2,13):
   a=2**m
   r=r+np.interp(x,np.linspace(0,1,a),rng.normal(size=a))*.13*a**(-.69)
  ridges.append(r)
 img=np.zeros((H,W,3),dtype='uint8')
 for l in range(0,H,60):
  y=np.arange(l,l+60)[:,None]/H
  dist=np.hypot((x-sx)*W/H,y-.406)
  p=(np.clip(y/.59,0,1)**.84*2)
  rgb=np.stack([np.interp(p,[0,1,2],ch) for ch in c[:3].T],axis=2)
  rgb=rgb+np.exp(-dist[:,:,None]*5)*[63,57,24]
  rgb[dist<.098]=[255,245,207] if j!=1 else [228,242,255]
  for k,r in enumerate(ridges):
   t=y-r
   rgb=np.where((t>=0)[:,:,None],c[k+3]+(np.clip(t,0,.2)*.9)[:,:,None]*(c[2]-c[k+3]),rgb)
  img[l:l+60]=np.clip(rgb+rng.normal(0,3,(60,W,1)),0,255)
 Image.fromarray(img).save('Assets/'+name+'.jpg',quality=93)
