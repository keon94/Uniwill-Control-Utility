namespace UCU.Core.Power
{
    /// <summary>What powers the machine: the battery or a charger.</summary>
    public enum PowerSourceKind
    {
        /// <summary>No charger supplies the machine.</summary>
        Battery = 0,

        /// <summary>A charger: the barrel adapter or USB-C, which UCU does not tell apart.</summary>
        Ac = 1,
    }
}
