# Generates Assets\app.ico (16-256 px, PNG-compressed) - an amber rounded tile with a sun.
param([string]$Out = (Join-Path $PSScriptRoot '..\Assets\app.ico'))

Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.IO;
public static class IconArt {
  static GraphicsPath Rounded(RectangleF r, float rad) {
    var p = new GraphicsPath(); float d = rad * 2;
    p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    p.CloseFigure(); return p;
  }
  public static byte[] Render(int s) {
    using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
    using (var g = Graphics.FromImage(bmp)) {
      g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      g.Clear(Color.Transparent);
      float pad = s <= 16 ? 0 : s * 0.04f;
      var tile = new RectangleF(pad, pad, s - 2 * pad, s - 2 * pad);
      using (var path = Rounded(tile, tile.Width * 0.24f))
      using (var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), Color.FromArgb(255, 255, 214, 112), Color.FromArgb(255, 255, 128, 56))) {
        g.FillPath(brush, path);
        if (s >= 32) using (var hl = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s + 1), Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))) {
          g.SetClip(path); g.FillRectangle(hl, 0, 0, s, s); g.ResetClip();
        }
      }
      var ink = Color.FromArgb(255, 58, 32, 8);
      float c = s / 2f;
      float core = s * (s <= 16 ? 0.19f : 0.165f);
      using (var b = new SolidBrush(ink)) g.FillEllipse(b, c - core, c - core, core * 2, core * 2);
      float r1 = s * (s <= 16 ? 0.31f : 0.265f), r2 = s * (s <= 16 ? 0.42f : 0.37f);
      using (var pen = new Pen(ink, Math.Max(1.4f, s * 0.068f))) {
        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
        for (int i = 0; i < 8; i++) {
          double a = i * Math.PI / 4;
          g.DrawLine(pen, c + (float)(Math.Cos(a) * r1), c + (float)(Math.Sin(a) * r1), c + (float)(Math.Cos(a) * r2), c + (float)(Math.Sin(a) * r2));
        }
      }
      using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }
  }
  public static void WriteIco(string path, int[] sizes) {
    var imgs = new byte[sizes.Length][];
    for (int i = 0; i < sizes.Length; i++) imgs[i] = Render(sizes[i]);
    using (var fs = File.Create(path)) using (var w = new BinaryWriter(fs)) {
      w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
      int offset = 6 + 16 * sizes.Length;
      for (int i = 0; i < sizes.Length; i++) {
        int sz = sizes[i];
        w.Write((byte)(sz >= 256 ? 0 : sz)); w.Write((byte)(sz >= 256 ? 0 : sz));
        w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(imgs[i].Length); w.Write(offset); offset += imgs[i].Length;
      }
      foreach (var img in imgs) w.Write(img);
    }
  }
}
'@

$full = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
[IconArt]::WriteIco($full, [int[]](16, 20, 24, 32, 40, 48, 64, 96, 128, 256))
[IO.File]::WriteAllBytes([IO.Path]::ChangeExtension($full, '.png'), [IconArt]::Render(256))
"Wrote $full"
