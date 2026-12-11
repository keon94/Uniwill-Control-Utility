namespace UCU.Core.Power
{
    /// <summary>What powers the machine: the battery, the barrel adapter or a USB-C charger.</summary>
    public enum PowerSourceKind
    {
        /// <summary>No charger supplies the machine.</summary>
        Battery = 0,

        /// <summary>The barrel adapter, or any charger the EC does not report as USB-C.</summary>
        Ac = 1,

        /// <summary>A USB-C charger alone. With the barrel adapter also in, the adapter wins.</summary>
        UsbC = 2,
    }
}
