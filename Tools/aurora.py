import numpy as np, subprocess
from PIL import Image,ImageDraw
w,h=960,540
rng=np.random.default_rng(88)
x=np.linspace(0,1,w,dtype='f')
y=np.linspace(0,1,h,dtype='f')[:,None]
base=np.zeros((h,w,3),'f')
base[:]=[5,8,29]+(y**2)[:,:,None]*[34,47,76]
for i in range(690):
 a,b=rng.integers(0,w),rng.integers(0,h)
 base[b,a]+=rng.uniform(15,160)
mask=np.ones((h,w),'f')
for j in range(3):
 z=.75+.06*j+.08*np.cos(6*x+j*2)
 for k in range(3,11):
  z+=np.interp(x,np.linspace(0,1,2**k),rng.normal(size=2**k))*.12/(2**k)**.6
 base[y>z]=[13-4*j,21-6*j,45-11*j]
 mask[y>z]=0
p=subprocess.Popen(['ffmpeg','-loglevel','error','-y','-f','rawvideo','-pixel_format','rgb24','-video_size','960x540','-framerate','24','-i','-','-vf','scale=1920:1080:flags=lanczos','-pix_fmt','yuv420p','-c:v','libx264','-threads','3','-preset','veryfast','-crf','17','Northern Drift.mp4'],stdin=subprocess.PIPE)
for t in np.arange(288)*(2*np.pi/288):
 frame=base.copy()
 for j,color in enumerate([[26,182,142],[103,67,196]]):
  u=x+j*.32
  arc=.48+.10*np.sin(6*u+t)+.065*np.sin(11*u-t)+.025*np.cos(23*u+2*t)-j*.13
  d=y-arc
  rays=.73+.11*np.cos(44*u+t)+.08*np.sin(107*u+2*t)+.04*np.sin(211*u-t)
  light=np.exp(-np.abs(d)*np.where(d>0,35,6))*rays*mask*(.64+.34*np.cos(u*7-t))
  frame+=light[:,:,None]*np.array(color)
 p.stdin.write(frame.clip(0,255).astype('uint8').tobytes())
p.stdin.close()
assert p.wait()==0
