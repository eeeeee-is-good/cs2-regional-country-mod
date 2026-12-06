using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Simulator
{
    /// <summary>
    /// A hand-described city that publishes CitySnapshots the way the mod will: seq starts at 1 and goes up by one per
    /// Capture, and lists are sorted. Values are declared, not simulated: nothing grows between captures.
    /// </summary>
    public sealed class SyntheticCity
    {
        private readonly SortedDictionary<string, OutsideConnectionInfo> _gates = new SortedDictionary<string, OutsideConnectionInfo>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, ResourceObservation> _resources = new SortedDictionary<string, ResourceObservation>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, double> _people = new SortedDictionary<string, double>(StringComparer.Ordinal);

        public SyntheticCity(string cityId)
        {
            if (string.IsNullOrEmpty(cityId)) throw new ArgumentException("cityId is required", nameof(cityId));
            CityId = cityId;
        }

        public string CityId { get; }
        /// <summary>Seq of the last captured snapshot; 0 before the first capture.</summary>
        public int LastSeq { get; private set; }
        /// <summary>The city's own clock. null = unknown (as for a real exporter that cannot read it yet).</summary>
        public double? GameDays { get; set; } = 0;

        /// <summary>A transport outside connection (road/rail/ship/air gate).</summary>
        public SyntheticCity Gate(string endpointKey, TransportMode mode)
        {
            _gates[endpointKey] = new OutsideConnectionInfo
            {
                EndpointKey = endpointKey,
                Kind = ConnectionKind.Transport,
                TransportModes = new List<TransportMode> { mode },
            };
            return this;
        }

        /// <summary>A utility connection (electricity, water, sewage). Never freight.</summary>
        public SyntheticCity Utility(string endpointKey, ConnectionKind kind)
        {
            if (kind == ConnectionKind.Transport) throw new ArgumentException("use Gate for transport connections", nameof(kind));
            _gates[endpointKey] = new OutsideConnectionInfo { EndpointKey = endpointKey, Kind = kind };
            return this;
        }

        /// <summary>Declares this city's observed figures for a resource, per game day. null = unknown, never zero.</summary>
        public SyntheticCity Resource(string resourceId, double? output, double? inputUse, double? capacity, int? producerCompanyCount = null)
        {
            _resources[resourceId] = new ResourceObservation
            {
                ResourceId = resourceId,
                RealizedOutputPerGameDay = output,
                InputUsePerGameDay = inputUse,
                CapacityEstimatePerGameDay = capacity,
                ProducerCompanyCount = producerCompanyCount,
            };
            return this;
        }

        public SyntheticCity RemoveResource(string resourceId) { _resources.Remove(resourceId); return this; }

        /// <summary>Declares the people of one group (settings: PeopleGroups). Employment, jobs and homes are left
        /// unreported, so they are worked out by the model's rules (CityModel.FromSnapshot).</summary>
        public SyntheticCity People(string groupId, double population)
        {
            _people[groupId] = population;
            return this;
        }

        /// <summary>Declares a population split over the groups like their default populations.</summary>
        public SyntheticCity People(double population, IEnumerable<PeopleGroup> groups)
        {
            var list = groups.OrderBy(g => g.Id, StringComparer.Ordinal).ToList();
            var defaults = list.Sum(g => g.DefaultPopulation);
            foreach (var g in list) _people[g.Id] = defaults > 0 ? population * g.DefaultPopulation / defaults : population / list.Count;
            return this;
        }

        /// <summary>Moves this city's clock forward. Nothing else changes: there is no production between captures.</summary>
        public SyntheticCity Advance(double gameDays)
        {
            if (gameDays < 0) throw new ArgumentOutOfRangeException(nameof(gameDays), "a city clock never runs backwards");
            if (GameDays != null) GameDays += gameDays;
            return this;
        }

        /// <summary>Publishes the next snapshot. Each call returns a fresh object; later edits to this city do not change it.</summary>
        public CitySnapshot Capture()
        {
            var snapshot = new CitySnapshot
            {
                CityId = CityId,
                Seq = LastSeq + 1,
                GameDays = GameDays,
                Resources = _resources.Values.Select(Copy).ToList(),
                OutsideConnections = _gates.Values.Select(Copy).ToList(),
                People = _people.Select(kv => new GroupObservation { GroupId = kv.Key, Population = kv.Value }).ToList(),
            };
            LastSeq = snapshot.Seq;
            return snapshot;
        }

        private static ResourceObservation Copy(ResourceObservation r) => new ResourceObservation
        {
            ResourceId = r.ResourceId,
            RealizedOutputPerGameDay = r.RealizedOutputPerGameDay,
            InputUsePerGameDay = r.InputUsePerGameDay,
            CapacityEstimatePerGameDay = r.CapacityEstimatePerGameDay,
            ProducerCompanyCount = r.ProducerCompanyCount,
        };

        private static OutsideConnectionInfo Copy(OutsideConnectionInfo o) => new OutsideConnectionInfo
        {
            EndpointKey = o.EndpointKey,
            Kind = o.Kind,
            TransportModes = o.TransportModes.OrderBy(m => m).ToList(),
        };
    }
}
