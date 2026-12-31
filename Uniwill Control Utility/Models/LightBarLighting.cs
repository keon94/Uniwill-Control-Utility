namespace Uniwill_Control_Utility.Models
{
    /// <summary>All a light bar profile sets on the front light bar.</summary>
    public sealed class LightBarLighting
    {
        public bool Power { get; set; } = true;
        public byte ColorR { get; set; }
        public byte ColorG { get; set; } = 255;
        public byte ColorB { get; set; } = 255;
        public int Brightness { get; set; } = 100;  // 10-100
        public int Effect { get; set; }             // 0 Static, 1 Breathing, 2 Wave, 3 Loading, 4 Marquee, 5 Meteor
        public int Speed { get; set; } = 5;         // 0-11, faster to the right
    }
}