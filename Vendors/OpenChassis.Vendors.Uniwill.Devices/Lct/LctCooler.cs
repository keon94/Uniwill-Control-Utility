using System.Diagnostics;
using System.Text;
using OpenChassis.Platform.Devices;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace OpenChassis.Vendors.Uniwill.Devices.Lct
{
    /// <summary>
    /// The LCT liquid coolers sold with Uniwill's laptops (XMG Oasis, TUXEDO Aquaris, Eluktronics
    /// Hydroc and others), over Bluetooth LE. Here are the commands and what the cooler reports;
    /// LctCooler.Link.cs opens and closes the link, LctCooler.Reconnect.cs brings it back.
    /// </summary>
    internal sealed partial class LctCooler : ILaptopCooler
    {
        private static readonly TimeSpan MeterPeriod = TimeSpan.FromSeconds(15);

        /// <summary>How long the water may take to flow after the pump starts.</summary>
        private static readonly TimeSpan FlowGrace = TimeSpan.FromSeconds(5);

        private readonly ILaptopCoolerOwner _owner;

        private Timer? _meterTimer;
        private DateTime _flowGraceEnd;
        private bool _pumpRunning;

        public LctCooler(ILaptopCoolerOwner owner)
        {
            _owner = owner;
            _linkWatch.LinkChanged += OnOsLinkChanged;
        }

        public string? FirmwareVersion { get; private set; }

        public FlowStatus Flow { get; private set; }

        public event EventHandler<FlowStatus>? FlowChanged;

        public event EventHandler<string>? FirmwareVersionReceived;

        public Task<bool> SetPumpAsync(PumpVoltage voltage) => SetPumpAsync(voltage, LctProtocol.PumpDuty);

        private async Task<bool> SetPumpAsync(PumpVoltage voltage, byte duty)
        {
            RequireConnection();
            OnPumpChanged(voltage != PumpVoltage.Off);
            return await SendAsync(LctProtocol.Pump(voltage, duty), "pump");
        }

        public async Task RampPumpAsync(PumpVoltage voltage)
        {
            if (!IsConnected)
                return;

            OnPumpChanged(true);
            await WriteFrameAsync(LctProtocol.Pump(voltage, LctProtocol.PumpDuty / 2));
            await Task.Delay(300);
            await WriteFrameAsync(LctProtocol.Pump(voltage));
        }

        public async Task<bool> SetFanAsync(FanSpeed speed)
        {
            RequireConnection();
            return await SendAsync(LctProtocol.Fan(speed), "fan");
        }

        public async Task<bool> SetLightAsync(RgbState mode, RgbColor color)
        {
            RequireConnection();
            return await SendAsync(LctProtocol.Light(mode, color), "RGB");
        }

        public async Task SleepAsync()
        {
            RequireConnection();
            await WriteFrameAsync(LctProtocol.Sleep());
            OnPumpChanged(false);
        }

        public async Task FillAsync(CancellationToken cancellationToken, Action<int>? onCycle)
        {
            RequireConnection();
            try
            {
                await WriteFrameAsync(LctProtocol.Filling(true));
                await SetFanAsync(FanSpeed.Percent50);

                for (int cycle = 1; cycle <= 8 && !cancellationToken.IsCancellationRequested; cycle++)
                {
                    onCycle?.Invoke(cycle);

                    await SetPumpAsync(PumpVoltage.Off);
                    await Task.Delay(500, cancellationToken);

                    await SetPumpAsync(PumpVoltage.V8, duty: 100);
                    await Task.Delay(5500, cancellationToken);

                    await SetPumpAsync(PumpVoltage.Off);
                    await Task.Delay(2500, cancellationToken);
                }
            }
            finally
            {
                await WriteFrameAsync(LctProtocol.Filling(false)); // also when it was cancelled
            }
        }

        private void RequireConnection()
        {
            if (!IsConnected)
                throw new InvalidOperationException("Not connected");
        }

        private Task<bool> SendAsync(byte[] frame, string what)
        {
            Debug.WriteLine($"[WaterCooler] Sending {what} command: {Convert.ToHexString(frame)}");
            return WriteFrameAsync(frame);
        }

        private async Task<bool> WriteFrameAsync(byte[] frame)
        {
            try
            {
                // With a response: the cooler drops unacknowledged writes that come in a row
                // right after it connected.
                return await WriteAsync(frame, GattWriteOption.WriteWithResponse);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WaterCooler] Write failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>The cooler is connected: asks who it is, and follows its flow meter.</summary>
        private void StartListening()
        {
            _ = Task.Run(async () =>
            {
                try { await WriteAsync(LctProtocol.QueryFirmware(), GattWriteOption.WriteWithoutResponse); }
                catch { /* older firmware may not answer */ }
            });

            StopMeter();
            _pumpRunning = false;
            Flow = FlowStatus.Off;
            _meterTimer = new Timer(_ => _ = WriteFrameAsync(LctProtocol.QueryMeter()), null, TimeSpan.Zero, MeterPeriod);
        }

        private void StopMeter()
        {
            _meterTimer?.Dispose();
            _meterTimer = null;
        }

        private void OnReceived(byte[] data)
        {
            if (data.Length < 2)
                return;

            if (!LctProtocol.IsFrame(data))
            {
                OnText(Encoding.UTF8.GetString(data).Trim('\0', '\r', '\n', ' '));
                return;
            }

            byte command = data[1];
            switch (command)
            {
                case LctProtocol.MeterPush:
                case LctProtocol.MeterQuery:
                    OnMeter(data[3]);
                    break;

                case LctProtocol.PumpCommand:
                    OnPumpChanged(data[2] == 1);
                    Debug.WriteLine($"[WaterCooler] Command 0x{command:X2} acknowledged");
                    break;

                case LctProtocol.FanCommand:
                case LctProtocol.LightCommand:
                    Debug.WriteLine($"[WaterCooler] Command 0x{command:X2} acknowledged");
                    break;
            }
        }

        /// <summary>The only text the cooler sends is its version, such as "MCU F/W Version: 2.0.0.4".</summary>
        private void OnText(string text)
        {
            if (!text.Contains("FW") && !text.Contains("F/W") && !text.Contains("Version"))
                return;

            FirmwareVersion = text;
            Debug.WriteLine($"[WaterCooler] Firmware version: {text}");
            FirmwareVersionReceived?.Invoke(this, text);
        }

        private void OnMeter(byte state)
        {
            // With the pump off the meter may still report what it saw before.
            if (!_pumpRunning)
                return;

            const byte flowing = 2;
            if (state == flowing)
            {
                _flowGraceEnd = DateTime.MinValue;
                SetFlow(FlowStatus.Ok);
            }
            else
            {
                SetFlow(DateTime.UtcNow < _flowGraceEnd ? FlowStatus.Starting : FlowStatus.Fault);
            }
        }

        private void OnPumpChanged(bool running)
        {
            if (running && !_pumpRunning)
            {
                _flowGraceEnd = DateTime.UtcNow + FlowGrace;
                SetFlow(FlowStatus.Starting);
            }
            else if (!running)
            {
                SetFlow(FlowStatus.Off);
            }
            _pumpRunning = running;
        }

        private void SetFlow(FlowStatus status)
        {
            if (Flow == status)
                return;

            Flow = status;
            FlowChanged?.Invoke(this, status);
        }
    }
}