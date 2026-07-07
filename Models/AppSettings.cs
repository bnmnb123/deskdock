namespace deskdock.Models
{
    public class AppSettings
    {
        public string AccentColor { get; set; } = "#FF0D6EFD"; // Default: Neon Blue
        public double BackgroundOpacity { get; set; } = 0.65;
        public double CircleSize { get; set; } = 80.0;
        public bool IsTopmost { get; set; } = true;
        public bool RunAtStartup { get; set; } = false;
        public double WindowWidth { get; set; } = 360.0;
        public double WindowHeight { get; set; } = 500.0;
        public string NotepadText { get; set; } = string.Empty;
        public string BubbleType { get; set; } = "Wave"; // Vector, Marble, Wave, Custom
        public string CustomBubblePath { get; set; } = string.Empty;
        public System.Collections.Generic.List<string> CustomBubbles { get; set; } = new();
        public string BgImagePath { get; set; } = string.Empty;
        public double BgImageZoom { get; set; } = 1.0;
        public double BgImageOffsetX { get; set; } = 0.0;
        public double BgImageOffsetY { get; set; } = 0.0;
        public double IconScale { get; set; } = 1.0;
    }
}
