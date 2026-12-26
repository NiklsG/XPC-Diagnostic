using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
class Logo {
 static void Main(){
  int[] sizes={16,20,24,32,40,48,64,96,128,256};
  using(var w=new BinaryWriter(File.Create("XPC.ico"))){
   w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
   int pos=6;
   w.BaseStream.SetLength(6+16*sizes.Length);
   foreach(int n in sizes){
    using(var bmp=new Bitmap(n,n))
    using(var g=Graphics.FromImage(bmp))
    using(var path=new GraphicsPath())
    using(var ms=new MemoryStream()){
     g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/256f,n/256f);
     path.AddArc(2,2,108,108,180,90);path.AddArc(146,2,108,108,270,90);path.AddArc(146,146,108,108,0,90);path.AddArc(2,146,108,108,90,90);path.CloseFigure();
     g.FillPath(new LinearGradientBrush(new Rectangle(0,0,256,256),Color.FromArgb(43,54,76),Color.FromArgb(12,15,25),65f),path);
     g.FillPolygon(Brushes.White,new[]{new Point(39,53),new Point(93,53),new Point(217,203),new Point(163,203)});
     g.FillPolygon(new SolidBrush(Color.FromArgb(139,92,246)),new[]{new Point(39,203),new Point(93,203),new Point(217,53),new Point(163,53)});
     g.FillPolygon(new SolidBrush(Color.FromArgb(139,92,246)),new[]{new Point(160,53),new Point(217,53),new Point(217,110)});
     bmp.Save(ms,ImageFormat.Png);
     int offset=(int)w.BaseStream.Length;w.BaseStream.Position=pos;w.Write((byte)n);w.Write((byte)n);w.Write((short)0);w.Write((short)1);w.Write((short)32);w.Write((int)ms.Length);w.Write(offset);pos+=16;
     w.BaseStream.Position=offset;w.Write(ms.ToArray());
    }
   }
  }
 }
}

