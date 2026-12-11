using UCU.Contracts;
using UCU.Core.Ec;

namespace UCU.Engine.Charging
{
    /// <summary>
    /// Keeps the owner's charge limit beside the engine log (ProgramData for the service),
    /// so the engine holds it from boot, before and without the app.
    /// </summary>
    public sealed class ChargeLimitStore
    {
        private readonly string _path;

        public ChargeLimitStore(string path) => _path = path;

        /// <summary>The saved limit, or null when none was set or the file is unreadable.</summary>
        public ChargeLimit? Load()
        {
            if (!File.Exists(_path))
                return null;

            ChargeLimitDto dto = EngineSerializer.Deserialize<ChargeLimitDto>(File.ReadAllBytes(_path));
            var limit = new ChargeLimit(dto.TargetPercent, dto.RestartDelta);
            limit.Validate();
            return limit;
        }

        public void Save(ChargeLimit limit)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            byte[] json = EngineSerializer.SerializeToUtf8Bytes(new ChargeLimitDto
            {
                TargetPercent = limit.TargetPercent,
                RestartDelta = limit.RestartDelta,
            });

            // Write-then-move: a crash mid-write must not leave a half file the next boot rejects.
            string temp = _path + ".tmp";
            File.WriteAllBytes(temp, json);
            File.Move(temp, _path, overwrite: true);
        }

        public void Delete() => File.Delete(_path);
    }
}
