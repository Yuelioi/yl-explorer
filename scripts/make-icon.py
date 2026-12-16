from pathlib import Path
from PIL import Image, ImageDraw
root = Path(__file__).resolve().parents[1] / "src/YueliExplorer"
s=4
im=Image.new("RGBA",(256*s,256*s))
d=ImageDraw.Draw(im)
def box(x0,y0,x1,y1,r,c):
    d.rounded_rectangle(tuple(n*s for n in (x0,y0,x1,y1)),radius=r*s,fill=c)
box(10,10,246,246,54,"#204F92")
box(32,54,145,192,21,"#72B0EF")
box(77,73,222,199,20,"#F9FCFF")
box(100,105,201,125,10,"#A2C8F3")
box(100,140,201,155,7,"#D0E2F8")
box(100,168,164,182,7,"#D0E2F8")
im.resize((256,256),Image.Resampling.LANCZOS).save(root/"app.ico",
    sizes=[(16,16),(20,20),(24,24),(32,32),(40,40),(48,48),(64,64),(128,128),(256,256)])
