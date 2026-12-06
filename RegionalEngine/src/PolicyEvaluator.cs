using System;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>The import tariff, the only policy. It is charged on world offers only, never on trade between the
    /// region's cities.</summary>
    public static class PolicyEvaluator
    {
        public static double TariffPerUnit(ImportTariff t, double worldProducerPrice) =>
            worldProducerPrice * t.AdValoremPercent / 100.0 + t.SpecificPerUnit;

        internal static ImportTariff? TariffFor(RegionManifest m, string resourceId) =>
            m.Parameters.ImportTariffs.FirstOrDefault(t => string.Equals(t.ResourceId, resourceId, StringComparison.Ordinal));
    }
}
