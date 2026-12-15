using System;
using Windows.UI;
using Windows.UI.Xaml.Media;

namespace MetroWorkspaceW10M.Services
{
    public class MetroPalette
    {
        public bool IsLight { get; set; }
        public SolidColorBrush BackgroundBrush { get; set; }
        public SolidColorBrush SurfaceBrush { get; set; }
        public SolidColorBrush SurfaceAltBrush { get; set; }
        public SolidColorBrush BorderBrush { get; set; }
        public SolidColorBrush TextPrimaryBrush { get; set; }
        public SolidColorBrush TextSecondaryBrush { get; set; }
        public SolidColorBrush TextMutedBrush { get; set; }
        public SolidColorBrush AccentBrush { get; set; }
        public SolidColorBrush AccentSoftBrush { get; set; }
        public Color AccentColor { get; set; }
    }

    public static class ThemeService
    {
        public static Color ParseHex(string hex, Color fallback)
        {
            try
            {
                if (string.IsNullOrEmpty(hex)) return fallback;
                string h = hex.Trim().TrimStart('#');
                if (h.Length == 6)
                {
                    byte r = Convert.ToByte(h.Substring(0, 2), 16);
                    byte g = Convert.ToByte(h.Substring(2, 2), 16);
                    byte b = Convert.ToByte(h.Substring(4, 2), 16);
                    return Color.FromArgb(255, r, g, b);
                }
                if (h.Length == 8)
                {
                    byte a = Convert.ToByte(h.Substring(0, 2), 16);
                    byte r = Convert.ToByte(h.Substring(2, 2), 16);
                    byte g = Convert.ToByte(h.Substring(4, 2), 16);
                    byte b = Convert.ToByte(h.Substring(6, 2), 16);
                    return Color.FromArgb(a, r, g, b);
                }
            }
            catch { }
            return fallback;
        }

        public static MetroPalette GetPalette(string themeName, string accentHex)
        {
            // Signature Lumia Teal (#00ABA9) default
            Color accent = ParseHex(accentHex, Color.FromArgb(255, 0, 171, 169));
            Color accentSoft = Color.FromArgb(42, accent.R, accent.G, accent.B);

            if (string.Equals(themeName, "Metro Light", StringComparison.OrdinalIgnoreCase))
            {
                return new MetroPalette
                {
                    IsLight = true,
                    BackgroundBrush = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                    SurfaceBrush = new SolidColorBrush(Color.FromArgb(255, 242, 242, 242)),
                    SurfaceAltBrush = new SolidColorBrush(Color.FromArgb(255, 230, 230, 230)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 204, 204, 204)),
                    TextPrimaryBrush = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)),
                    TextSecondaryBrush = new SolidColorBrush(Color.FromArgb(255, 92, 92, 92)),
                    TextMutedBrush = new SolidColorBrush(Color.FromArgb(255, 138, 138, 138)),
                    AccentBrush = new SolidColorBrush(accent),
                    AccentSoftBrush = new SolidColorBrush(accentSoft),
                    AccentColor = accent
                };
            }
            if (string.Equals(themeName, "Lumia Slate", StringComparison.OrdinalIgnoreCase))
            {
                return new MetroPalette
                {
                    IsLight = false,
                    BackgroundBrush = new SolidColorBrush(Color.FromArgb(255, 13, 17, 23)),
                    SurfaceBrush = new SolidColorBrush(Color.FromArgb(255, 22, 27, 34)),
                    SurfaceAltBrush = new SolidColorBrush(Color.FromArgb(255, 33, 38, 45)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 48, 54, 61)),
                    TextPrimaryBrush = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                    TextSecondaryBrush = new SolidColorBrush(Color.FromArgb(255, 158, 168, 180)),
                    TextMutedBrush = new SolidColorBrush(Color.FromArgb(255, 110, 118, 129)),
                    AccentBrush = new SolidColorBrush(accent),
                    AccentSoftBrush = new SolidColorBrush(accentSoft),
                    AccentColor = accent
                };
            }
            // Default: Pure Windows Phone AMOLED Black (#000000)
            return new MetroPalette
            {
                IsLight = false,
                BackgroundBrush = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)),
                SurfaceBrush = new SolidColorBrush(Color.FromArgb(255, 17, 17, 17)),
                SurfaceAltBrush = new SolidColorBrush(Color.FromArgb(255, 28, 28, 28)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 48, 48, 48)),
                TextPrimaryBrush = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                TextSecondaryBrush = new SolidColorBrush(Color.FromArgb(255, 160, 160, 160)),
                TextMutedBrush = new SolidColorBrush(Color.FromArgb(255, 110, 110, 110)),
                AccentBrush = new SolidColorBrush(accent),
                AccentSoftBrush = new SolidColorBrush(accentSoft),
                AccentColor = accent
            };
        }
    }
}
