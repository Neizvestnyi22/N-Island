using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NIsland.Pages
{
    /// <summary>Цветные значки страницы «Персонаж»: эмодзи в WPF получаются чёрно-белыми, поэтому нарисованы фигурами (поле 24×24).</summary>
    static class PetIcons
    {
        static readonly Dictionary<string, ImageSource> Made = new();

        public static Image Get(string key, double size = 20)
        {
            if (!Made.TryGetValue(key, out var src)) Made[key] = src = Make(key);
            return new Image { Source = src, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        }

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static Brush F(string hex) { var b = new SolidColorBrush(C(hex)); b.Freeze(); return b; }
        /// <summary>Шар: свет слева сверху, тень справа снизу.</summary>
        static Brush Ball(string light, string dark)
        {
            var b = new RadialGradientBrush(C(light), C(dark)) { Center = new Point(0.38, 0.32), GradientOrigin = new Point(0.32, 0.24), RadiusX = 0.8, RadiusY = 0.8 };
            b.Freeze(); return b;
        }
        static Brush Down(string top, string bottom) { var b = new LinearGradientBrush(C(top), C(bottom), 90); b.Freeze(); return b; }
        static Pen P(string hex, double w) => new(F(hex), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

        static ImageSource Make(string key)
        {
            var g = new DrawingGroup();
            using (var d = g.Open())
            {
                void Dot(string hex, double x, double y, double r) => d.DrawEllipse(F(hex), null, new Point(x, y), r, r);
                void Path(Brush b, Pen p, string data) => d.DrawGeometry(b, p, Geometry.Parse(data));
                d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
                switch (key)
                {
                    case "apple":
                        Path(Ball("#FF8A7A", "#C8102E"), null, "M12,7.6 C9.6,5.4 3,6 3,13 C3,18 6.4,22 9,22 C10.4,22 10.9,21.3 12,21.3 C13.1,21.3 13.6,22 15,22 C17.6,22 21,18 21,13 C21,6 14.4,5.4 12,7.6 Z");
                        Path(null, P("#7A4A24", 1.6), "M12,8 C12,6 12.4,4.4 13.4,3");
                        Path(Down("#7BE07A", "#2E9E45"), null, "M13.4,5 C14.4,2.2 17.4,1.6 19.4,2.4 C18.8,4.8 16,6 13.4,5 Z");
                        Path(F("#70FFFFFF"), null, "M6,11.4 C6.2,9.4 7.4,8.6 8.6,8.6 C7.4,9.6 7,10.6 6.9,12 Z");
                        break;
                    case "cookie":
                        d.DrawEllipse(Ball("#F2C384", "#A86A2B"), null, new Point(12, 12), 9.6, 9.6);
                        foreach (var (x, y, r) in new[] { (8.4, 8.0, 1.7), (14.6, 7.2, 1.3), (16.4, 12.6, 1.8), (10.8, 13.4, 1.6), (7.0, 14.8, 1.2), (13.6, 17.6, 1.5) }) { Dot("#5A3216", x, y, r); Dot("#8A5730", x - r * 0.3, y - r * 0.35, r * 0.4); }
                        break;
                    case "coffee":
                        Path(null, P("#E4E7EE", 2), "M17.4,11 C21.8,10.4 21.6,16.4 17,16.2");
                        Path(Down("#FFFFFF", "#C3C9D6"), null, "M4,9 L18,9 L17,18.6 C16.8,20.4 15.8,21 14.4,21 L7.6,21 C6.2,21 5.2,20.4 5,18.6 Z");
                        d.DrawEllipse(F("#6B4226"), P("#FFFFFF", 1), new Point(11, 9), 6.6, 1.7);
                        Path(null, P("#B0FFFFFF", 1.3), "M8.6,6 C7.6,4.8 9.6,4 8.6,2.4 M13,6 C12,4.8 14,4 13,2.4");
                        break;
                    case "cake":
                        Path(Down("#F6CF95", "#D79A55"), null, "M2.6,12 L21.4,12 L21.4,21 L2.6,21 Z");
                        Path(F("#FFF6EC"), null, "M2.6,15.6 L21.4,15.6 L21.4,17.4 L2.6,17.4 Z");
                        Path(Down("#FF9EC2", "#EE5E93"), null, "M2.6,12.6 C2.6,9 6,8 12,8 C18,8 21.4,9 21.4,12.6 C21.4,14.4 19,14.4 18.6,13 C18,15.6 15.2,15.2 15,13.2 C14.4,15.2 11.4,15.2 11,13.2 C10.4,15 7.4,15 7,13 C6.4,14.4 2.6,14.6 2.6,12.6 Z");
                        d.DrawEllipse(Ball("#FF7A7A", "#C0152F"), null, new Point(12, 6), 2.6, 2.6);
                        Path(null, P("#4A9E4A", 1), "M12,3.6 C12.2,2.6 12.8,2 13.8,1.8");
                        break;
                    case "ball":
                        d.DrawEllipse(Ball("#6E6A8E", "#14121F"), null, new Point(12, 12), 9.8, 9.8);
                        d.DrawEllipse(Ball("#FFFFFF", "#C9CCDA"), null, new Point(12.4, 11.6), 4.6, 4.6);
                        Path(null, P("#20202C", 1.2), "M12.4,11.2 C14.2,11.2 14.2,8.8 12.4,8.8 C10.6,8.8 10.6,11.2 12.4,11.2 C14.8,11.2 14.8,14.4 12.4,14.4 C10,14.4 10,11.2 12.4,11.2 Z");
                        break;
                    case "dice":
                        Path(F("#FFFFFF"), null, "M12,1.8 L21.4,6.6 L12,11.6 L2.6,6.6 Z");
                        Path(F("#DDE2EC"), null, "M2.6,6.6 L12,11.6 L12,22.4 L2.6,17.2 Z");
                        Path(F("#B4BCCB"), null, "M21.4,6.6 L12,11.6 L12,22.4 L21.4,17.2 Z");
                        d.DrawEllipse(F("#E5384F"), null, new Point(12, 6.7), 2, 1.15);
                        foreach (var (x, y) in new[] { (5.2, 10.6), (7.3, 14.4), (9.4, 18.2) }) d.DrawEllipse(F("#2A2E3A"), null, new Point(x, y), 1, 1.35);
                        foreach (var (x, y) in new[] { (14.6, 13.2), (18.9, 15.6), (14.6, 18.6), (18.9, 10.4) }) d.DrawEllipse(F("#2A2E3A"), null, new Point(x, y), 1, 1.35);
                        break;
                    case "coin":
                        d.DrawEllipse(F("#B8790A"), null, new Point(12.8, 12.6), 9.4, 9.4);
                        d.DrawEllipse(Ball("#FFEFA0", "#F0A818"), null, new Point(11.6, 11.6), 9.4, 9.4);
                        d.DrawEllipse(null, P("#D9920E", 1.1), new Point(11.6, 11.6), 6.9, 6.9);
                        Path(F("#C9820A"), null, "M11.6,7 L12.9,10 L16.1,10.3 L13.7,12.4 L14.4,15.6 L11.6,13.9 L8.8,15.6 L9.5,12.4 L7.1,10.3 L10.3,10 Z");
                        break;
                    case "timer":
                        Path(null, P("#C7CCD8", 2), "M12,4.8 L12,2.6 M9.6,2.4 L14.4,2.4 M18.6,6.4 L20,5");
                        d.DrawEllipse(Ball("#FF8E72", "#D6321F"), null, new Point(12, 13.4), 8.8, 8.8);
                        d.DrawEllipse(F("#FFFFFF"), null, new Point(12, 13.4), 6.4, 6.4);
                        Path(null, P("#2A2E3A", 1.5), "M12,13.4 L12,9.6 M12,13.4 L14.8,14.8");
                        break;
                    case "hat":
                        Path(Down("#5A5F74", "#23263A"), null, "M6,3.4 C9,2.4 15,2.4 18,3.4 L17.2,16 L6.8,16 Z");
                        Path(F("#E5384F"), null, "M6.6,12.4 L17.4,12.4 L17.2,16 L6.8,16 Z");
                        d.DrawEllipse(Down("#4A4F64", "#1C1F30"), null, new Point(12, 17.4), 10.6, 3);
                        Path(Down("#5A5F74", "#23263A"), null, "M6.9,15.2 C9,16.4 15,16.4 17.1,15.2 L17,16.6 C15,17.8 9,17.8 7,16.6 Z");
                        break;
                    case "pizza":
                        Path(Down("#FFD873", "#F2A93B"), P("#D98A2B", 0.6), "M3.4,6.4 Q12,2.6 20.6,6.4 L12,22 Z");
                        Path(Down("#D08A45", "#A7622A"), null, "M2.4,6.8 Q12,0.8 21.6,6.8 L20.2,8.6 Q12,3.8 3.8,8.6 Z");
                        foreach (var (x, y) in new[] { (9.2, 9.4), (14.6, 10.2), (12.0, 15.2) }) d.DrawEllipse(Ball("#FF7A66", "#C4281C"), null, new Point(x, y), 1.9, 1.9);
                        break;
                    case "melon":
                        Path(Down("#49C96D", "#1E7E3E"), null, "M2,8 L22,8 Q21.4,20 12,20.4 Q2.6,20 2,8 Z");
                        Path(F("#E9FFE4"), null, "M3.6,8 L20.4,8 Q19.8,18.4 12,18.8 Q4.2,18.4 3.6,8 Z");
                        Path(Down("#FF7383", "#F0334A"), null, "M4.6,8 L19.4,8 Q18.8,17.2 12,17.6 Q5.2,17.2 4.6,8 Z");
                        foreach (var (x, y) in new[] { (8.4, 11.0), (12.0, 12.8), (15.6, 11.0), (10.4, 15.0), (13.8, 15.2) }) d.DrawEllipse(F("#3A1016"), null, new Point(x, y), 0.6, 1.0);
                        break;
                    case "rock":
                        Path(Ball("#C9CFDA", "#5E6675"), null, "M4,15 Q2.6,9.4 8,6.4 Q13,3.4 17.8,7.2 Q22.4,11 20.6,16 Q19,20 12,20 Q5.4,20 4,15 Z");
                        Path(null, P("#50FFFFFF", 1.2), "M7.4,11 Q9,8.2 12,7.6");
                        break;
                    case "scissors":
                        Path(null, P("#D5DCE8", 2.4), "M8.6,15.6 L17.4,3 M15.4,15.6 L6.6,3");
                        d.DrawEllipse(null, P("#FF4D5E", 2.2), new Point(7.4, 18.4), 2.9, 2.9); d.DrawEllipse(null, P("#FF4D5E", 2.2), new Point(16.6, 18.4), 2.9, 2.9);
                        break;
                    case "paper":
                        Path(Down("#FFFFFF", "#D3DBEA"), null, "M5,3.6 Q5,2 6.6,2 L14.6,2 L19,6.4 L19,20.4 Q19,22 17.4,22 L6.6,22 Q5,22 5,20.4 Z");
                        Path(F("#B3BED2"), null, "M14.6,2 L14.6,6.4 L19,6.4 Z");
                        Path(null, P("#7FA3E8", 1.3), "M8,10.4 L16,10.4 M8,13.8 L16,13.8 M8,17.2 L13,17.2");
                        break;
                    case "gift":
                        d.DrawRoundedRectangle(Down("#57C7FF", "#1E7BE0"), null, new Rect(3.6, 10, 16.8, 11.6), 1.6, 1.6);
                        d.DrawRoundedRectangle(Down("#7FD6FF", "#2E90F0"), null, new Rect(2.4, 6.8, 19.2, 4.4), 1.4, 1.4);
                        d.DrawRectangle(F("#FFE066"), null, new Rect(10.5, 6.8, 3, 14.8));
                        Path(null, P("#FFD23A", 2), "M12,6.6 Q5.6,6.4 7,3.2 Q9.6,1 12,6.6 Q14.4,1 17,3.2 Q18.4,6.4 12,6.6");
                        break;
                    case "trick":
                        Path(Down("#B48CFF", "#5E35C8"), null, "M3.4,19.4 Q2,21 3.4,22 Q4.8,22.8 6,21.4 L16.4,10 L14,7.6 Z");
                        Path(Ball("#FFF6B0", "#FFB300"), null, "M17,1.4 L18.5,4.9 L22.4,5.2 L19.4,7.8 L20.4,11.6 L17,9.5 L13.6,11.6 L14.6,7.8 L11.6,5.2 L15.5,4.9 Z");
                        d.DrawEllipse(F("#FFE9A0"), null, new Point(6.6, 6), 1.1, 1.1); d.DrawEllipse(F("#9FE0FF"), null, new Point(20, 16.6), 1.2, 1.2);
                        break;
                    case "dress":
                        Path(Ball("#FF9DC0", "#D8316F"), null, "M12,12 Q4,5 2.4,7.6 Q0.8,12 2.4,16.4 Q4,19 12,12 Q20,5 21.6,7.6 Q23.2,12 21.6,16.4 Q20,19 12,12 Z");
                        d.DrawRoundedRectangle(Ball("#FFD0E0", "#E0558A"), null, new Rect(9.4, 9.2, 5.2, 5.6), 1.8, 1.8);
                        break;
                    case "medal":
                    case "nomedal":
                    {
                        bool on = key == "medal";
                        Path(F(on ? "#FF5A6E" : "#3A3F4A"), null, "M6.4,1.6 L11,1.6 L14.6,10 L10.4,11.4 Z"); Path(F(on ? "#4EA8FF" : "#4A505C"), null, "M17.6,1.6 L13,1.6 L9.4,10 L13.6,11.4 Z");
                        d.DrawEllipse(on ? Ball("#FFF3B0", "#F0A400") : Ball("#8A909C", "#4A505C"), P(on ? "#D98A00" : "#3A3F4A", 0.7), new Point(12, 15.6), 6.2, 6.2);
                        Path(F(on ? "#FFFBE0" : "#9AA0AC"), null, "M12,11.6 L13.2,14.2 L16,14.5 L13.9,16.4 L14.5,19.2 L12,17.8 L9.5,19.2 L10.1,16.4 L8,14.5 L10.8,14.2 Z");
                        break;
                    }
                    case "done":
                        d.DrawEllipse(Ball("#8CF2A0", "#22B14C"), null, new Point(12, 12), 9.4, 9.4); Path(null, P("#FFFFFF", 2.6), "M7.6,12.4 L10.8,15.6 L16.6,8.8");
                        break;
                    case "todo":
                        d.DrawEllipse(null, P("#60FFFFFF", 2), new Point(12, 12), 8.6, 8.6);
                        break;
                    case "bolt": Path(Down("#A6F7A0", "#22B14C"), null, "M14,1.6 L4.4,13.6 L11,13.6 L9.4,22.4 L19.6,9.8 L12.8,9.8 Z"); break;
                    case "heart": Path(Ball("#FF9DB4", "#E0153F"), null, "M12,21 C5,15.6 2,12 2,8 C2,4.8 4.4,2.8 7,2.8 C9.2,2.8 11,4 12,6 C13,4 14.8,2.8 17,2.8 C19.6,2.8 22,4.8 22,8 C22,12 19,15.6 12,21 Z"); break;
                    case "star": Path(Ball("#FFF6B0", "#FFB300"), P("#F09A00", 0.7), "M12,1.8 L15,8.4 L22.2,9.2 L16.8,14 L18.4,21.2 L12,17.5 L5.6,21.2 L7.2,14 L1.8,9.2 L9,8.4 Z"); break;
                    case "gold": Path(Ball("#FFFFFF", "#FF8A00"), P("#FFFFFF", 1.1), "M12,1.8 L15,8.4 L22.2,9.2 L16.8,14 L18.4,21.2 L12,17.5 L5.6,21.2 L7.2,14 L1.8,9.2 L9,8.4 Z"); break;
                }
            }
            var img = new DrawingImage(g);
            img.Freeze();
            return img;
        }
    }
}
