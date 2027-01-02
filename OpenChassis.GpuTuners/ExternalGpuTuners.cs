using OpenChassis.GpuTuners.MVolt;

namespace OpenChassis.GpuTuners
{
    /// <summary>Every external GPU tuner OpenChassis supports. A new one is added here and nowhere else.</summary>
    public static class ExternalGpuTuners
    {
        /// <summary>
        /// In the order the settings list shows them, after "App-based". Each is wrapped in
        /// <see cref="ContainedGpuTuner"/>: a third-party tool's failure never reaches OpenChassis.
        /// </summary>
        public static IReadOnlyList<IExternalGpuTuner> All { get; } = new IExternalGpuTuner[]
        {
            new MVoltTuner(),
        }.Select(tool => (IExternalGpuTuner)new ContainedGpuTuner(tool, fault => Faulted?.Invoke(fault))).ToList();

        /// <summary>A tuner call threw and was contained; the app logs it.</summary>
        public static event Action<GpuTunerFault>? Faulted;

        /// <summary>
        /// Where tuners apply profiles without a consent prompt: set by the app once its engine
        /// connection exists. Null leaves each tuner to start its tool itself.
        /// </summary>
        public static IPrivilegedTunerHost? Host { get; set; }

        /// <summary>The tuner saved under <paramref name="id"/>, or null.</summary>
        public static IExternalGpuTuner? Find(string? id) =>
            string.IsNullOrEmpty(id)
                ? null
                : All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
