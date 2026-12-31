namespace Uniwill_Control_Utility.Views.Controls
{
    /// <summary>A fan's speed as the cards show it: the percentage, and the RPM of a laptop that reports it.</summary>
    internal static class FanSpeedText
    {
        public static string For(int percent, int rpm) => (percent > 0, rpm > 0) switch
        {
            (true, true) => $"{percent}% · {rpm:N0} RPM",
            (true, false) => $"{percent}%",
            (false, true) => $"{rpm:N0} RPM",
            _ => "--",
        };
    }
}
