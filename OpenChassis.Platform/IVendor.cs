namespace OpenChassis.Platform
{
    /// <summary>A maker's laptops. Each vendor project implements it once.</summary>
    public interface IVendor
    {
        string Name { get; }

        /// <summary>This vendor's definition of <paramref name="machine"/>; null when it is not one of its laptops.</summary>
        Chassis? Identify(Machine machine);
    }

    /// <summary>Any laptop no vendor recognises. OpenChassis knows nothing about it, so every fact keeps its default.</summary>
    public class GenericVendor : IVendor
    {
        public string Name => "Generic";

        public Chassis Identify(Machine machine) => new()
        {
            Name = machine.Model.Length > 0 ? machine.Model : "Unknown laptop",
            Matches = _ => true,
        };
    }

    public static class VendorSelection
    {
        /// <summary>The vendor that recognises <paramref name="machine"/>. When none or several do, <paramref name="generic"/>.</summary>
        public static T For<T>(this IReadOnlyList<T> vendors, Machine machine, T generic) where T : IVendor
        {
            T[] matches = vendors.Where(vendor => vendor.Identify(machine) is not null).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : generic;
        }
    }
}
