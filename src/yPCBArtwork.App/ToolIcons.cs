// yPCBArtwork - 왼쪽 도구 막대 아이콘 (24x24, 코드로 그림 — ySchCAD 도구 막대와 같은 방식)
using System.Drawing.Drawing2D;

namespace YPcb.App;

static class ToolIcons
{
    static readonly Color Ink = Color.FromArgb(40, 40, 40), Blue = Color.FromArgb(0, 70, 170), Red = Color.FromArgb(200, 45, 50), Grn = Color.FromArgb(20, 130, 50),
        Org = Color.FromArgb(225, 120, 0), Top = Color.FromArgb(215, 60, 65), Bot = Color.FromArgb(50, 120, 230), Gold = Color.FromArgb(215, 170, 60), Board = Color.FromArgb(30, 110, 60);

    public static Bitmap Get(string key)
    {
        var bmp = new Bitmap(24, 24);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var ink = new Pen(Ink, 1.6f); using var red = new Pen(Red, 1.8f); using var grn = new Pen(Grn, 1.8f);
        using var inkB = new SolidBrush(Ink); using var redB = new SolidBrush(Red); using var grnB = new SolidBrush(Grn); using var orgB = new SolidBrush(Org);
        using var topB = new SolidBrush(Top); using var botB = new SolidBrush(Bot); using var goldB = new SolidBrush(Gold);
        void T(string s, float size, Brush b, float x = 12, float y = 12, FontStyle st = FontStyle.Bold)
        {
            using var f = new Font("Segoe UI", size, st, GraphicsUnit.Pixel);
            var sz = g.MeasureString(s, f);
            g.DrawString(s, f, b, x - sz.Width / 2, y - sz.Height / 2);
        }
        void Arrow(Pen p, float x1, float y1, float x2, float y2) { using var a = (Pen)p.Clone(); a.CustomEndCap = new AdjustableArrowCap(3.5f, 3.5f); g.DrawLine(a, x1, y1, x2, y2); }
        void Trace(Color c, float w, params PointF[] pts) { using var p = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; g.DrawLines(p, pts); }
        void Pad(Brush b, float x, float y, float s = 5) => g.FillRectangle(b, x - s / 2, y - s / 2, s, s);
        void ViaAt(float x, float y, float r = 4) { g.FillEllipse(goldB, x - r, y - r, 2 * r, 2 * r); g.FillEllipse(Brushes.White, x - r / 2.4f, y - r / 2.4f, r / 1.2f, r / 1.2f); }
        void Chip(float x, float y, float w, float h)
        {
            using var body = new SolidBrush(Color.FromArgb(55, 55, 60));
            g.FillRectangle(body, x, y, w, h);
            for (float px = x + 2; px < x + w - 1; px += 4) { g.FillRectangle(Brushes.Silver, px, y - 3, 2, 3); g.FillRectangle(Brushes.Silver, px, y + h, 2, 3); }
        }
        switch (key)
        {
            case "open":
                using (var a = new SolidBrush(Color.FromArgb(240, 200, 90))) g.FillPolygon(a, new PointF[] { new(2, 6), new(9, 6), new(11, 8), new(20, 8), new(20, 20), new(2, 20) });
                using (var a = new SolidBrush(Color.FromArgb(250, 220, 120))) g.FillPolygon(a, new PointF[] { new(5, 11), new(23, 11), new(20, 20), new(2, 20) });
                g.DrawPolygon(ink, new PointF[] { new(2, 6), new(9, 6), new(11, 8), new(20, 8), new(20, 11), new(23, 11), new(20, 20), new(2, 20) }); break;
            case "save":
                using (var a = new SolidBrush(Color.FromArgb(60, 90, 160))) { g.FillRectangle(a, 3, 3, 18, 18); g.FillRectangle(Brushes.White, 7, 3, 10, 7); g.FillRectangle(Brushes.White, 6, 13, 12, 8); g.FillRectangle(a, 13, 4, 3, 5); }
                g.DrawRectangle(ink, 3, 3, 18, 18); break;
            case "undo": using (var p = new Pen(Blue, 2.4f)) { g.DrawArc(p, 6, 7, 14, 12, 200, 250); Arrow(p, 9, 6, 4, 9); } break;
            case "redo": using (var p = new Pen(Blue, 2.4f)) { g.DrawArc(p, 4, 7, 14, 12, 90, 250); Arrow(p, 15, 6, 20, 9); } break;
            case "fit":
                using (var b = new SolidBrush(Board)) g.FillRectangle(b, 6, 7, 12, 10);
                using (var p = new Pen(Grn, 1.8f)) { Arrow(p, 5, 5, 1, 1); Arrow(p, 19, 5, 23, 1); Arrow(p, 5, 19, 1, 23); Arrow(p, 19, 19, 23, 23); } break;
            case "zoomin": case "zoomout":
                using (var p = new Pen(Ink, 2f)) { g.FillEllipse(Brushes.White, 3, 3, 13, 13); g.DrawEllipse(p, 3, 3, 13, 13); }
                using (var p = new Pen(Ink, 3.2f)) g.DrawLine(p, 14, 14, 21, 21);
                g.DrawLine(grn, 6, 9.5f, 13, 9.5f); if (key == "zoomin") g.DrawLine(grn, 9.5f, 6, 9.5f, 13);
                break;
            case "select":
                var arrow = new PointF[] { new(6, 3), new(6, 19), new(10, 15), new(13, 21), new(16, 20), new(13, 14), new(18, 14) };
                g.FillPolygon(Brushes.White, arrow); g.DrawPolygon(ink, arrow); break;
            case "place":
                Chip(3, 4, 10, 6); Chip(11, 14, 10, 6);
                using (var p = new Pen(Org, 2f)) Arrow(p, 18, 3, 18, 10); break;
            case "route":
                Pad(topB, 4, 19); Pad(topB, 20, 5);
                Trace(Top, 2.2f, new(4, 19), new(10, 19), new(16, 13), new(16, 5), new(20, 5));
                T("A", 9, orgB, 7, 7); break;
            case "stop": using (var b = new SolidBrush(Color.FromArgb(200, 40, 40))) g.FillRectangle(b, 5, 5, 14, 14); break;
            case "manual":
                Pad(topB, 4, 20);
                Trace(Top, 2.2f, new(4, 20), new(11, 20), new(11, 13));
                using (var p = new Pen(Ink, 1.4f)) { g.FillPolygon(orgB, new PointF[] { new(13, 11), new(21, 3), new(23, 5), new(15, 13) }); g.DrawPolygon(p, new PointF[] { new(13, 11), new(21, 3), new(23, 5), new(15, 13) }); }
                g.FillPolygon(inkB, new PointF[] { new(11, 13), new(13, 11), new(15, 13) }); break;
            case "tidy":
                // 지그재그(흐림) → 반듯한 45° 선 + 반짝
                using (var p = new Pen(Color.FromArgb(120, Top), 1.4f) { DashStyle = DashStyle.Dot }) g.DrawLines(p, new PointF[] { new(3, 20), new(6, 20), new(6, 16), new(10, 16), new(10, 12), new(13, 12) });
                Trace(Top, 2.4f, new(3, 20), new(8, 20), new(17, 11), new(21, 11));
                using (var p = new Pen(Gold, 1.6f)) { g.DrawLine(p, 18, 2, 18, 8); g.DrawLine(p, 15, 5, 21, 5); g.DrawLine(p, 16, 3, 20, 7); g.DrawLine(p, 20, 3, 16, 7); }
                break;
            case "reroute":
                Pad(topB, 4, 19); Pad(topB, 20, 19);
                using (var p = new Pen(Color.FromArgb(120, Top), 1.4f) { DashStyle = DashStyle.Dot }) g.DrawLine(p, 4, 19, 20, 19);
                using (var p = new Pen(Grn, 2.2f)) { g.DrawArc(p, 5, 4, 14, 14, 200, 230); Arrow(p, 17, 7, 19, 11); } break;
            case "delete":
                Trace(Bot, 2.4f, new(3, 18), new(10, 18), new(16, 12)); ViaAt(16, 12, 3.5f);
                using (var p = new Pen(Red, 3f)) { g.DrawLine(p, 13, 3, 21, 11); g.DrawLine(p, 21, 3, 13, 11); } break;
            case "rotate": using (var p = new Pen(Grn, 2.4f)) { g.DrawArc(p, 4, 4, 16, 16, -60, 290); Arrow(p, 17, 4, 20, 9); } T("R", 8, inkB); break;
            case "flip":
                g.FillRectangle(topB, 3, 5, 18, 5); g.FillRectangle(botB, 3, 14, 18, 5);
                using (var p = new Pen(Ink, 1.8f)) { Arrow(p, 8, 9, 8, 15); Arrow(p, 16, 15, 16, 9); } break;
            case "lock":
                using (var p = new Pen(Ink, 2.2f)) g.DrawArc(p, 7, 3, 10, 12, 180, 180);
                using (var b = new SolidBrush(Gold)) g.FillRectangle(b, 5, 10, 14, 11);
                g.DrawRectangle(ink, 5, 10, 14, 11); g.FillEllipse(inkB, 10.5f, 13.5f, 3, 3); g.FillRectangle(inkB, 11.3f, 15, 1.4f, 3.5f); break;
            case "layer":
                g.FillPolygon(botB, new PointF[] { new(2, 15), new(12, 10), new(22, 15), new(12, 20) });
                g.FillPolygon(topB, new PointF[] { new(2, 9), new(12, 4), new(22, 9), new(12, 14) });
                g.DrawPolygon(new Pen(Color.White, 1f), new PointF[] { new(2, 9), new(12, 4), new(22, 9), new(12, 14) }); break;
            case "measure":
                using (var b = new SolidBrush(Color.FromArgb(250, 220, 110))) g.FillPolygon(b, new PointF[] { new(2, 17), new(17, 2), new(22, 7), new(7, 22) });
                g.DrawPolygon(ink, new PointF[] { new(2, 17), new(17, 2), new(22, 7), new(7, 22) });
                for (int i = 1; i <= 5; i++) { float t = i / 6f; float x = 2 + 15 * t, y = 17 - 15 * t; g.DrawLine(ink, x, y, x + (i % 2 == 0 ? 3 : 2), y + (i % 2 == 0 ? 3 : 2)); }
                break;
            case "drc":
                T("DRC", 8, inkB, 12, 6); g.DrawLines(new Pen(Grn, 2.6f), new PointF[] { new(6, 15), new(10, 19), new(18, 11) }); break;
            case "pour":
                using (var b = new SolidBrush(Color.FromArgb(150, Bot))) g.FillRectangle(b, 3, 3, 18, 18);
                using (var b = new SolidBrush(Color.FromArgb(30, 30, 35))) g.FillEllipse(b, 8, 8, 8, 8);
                g.FillEllipse(goldB, 10, 10, 4, 4);
                g.DrawRectangle(new Pen(Bot, 1.4f), 3, 3, 18, 18); break;
            case "gerber":
                using (var a = new SolidBrush(Color.FromArgb(200, 170, 70))) g.FillRectangle(a, 4, 6, 16, 15);
                g.DrawRectangle(ink, 4, 6, 16, 15); g.FillRectangle(inkB, 4, 6, 16, 3);
                T("GBR", 7, inkB, 12, 15); using (var p = new Pen(Org, 2.2f)) Arrow(p, 18, 1, 18, 8); break;
            case "text": T("A", 17, inkB, 12, 11, FontStyle.Regular); g.DrawLine(new Pen(Color.FromArgb(150, 150, 150), 2), 4, 21, 20, 21); break;
            case "help":
                using (var b = new SolidBrush(Color.FromArgb(40, 110, 200))) g.FillEllipse(b, 2, 2, 20, 20);
                T("?", 15, Brushes.White, 12, 11.5f); break;
            default: T(key.Length > 2 ? key[..2] : key, 9, inkB); break;
        }
        return bmp;
    }
}
