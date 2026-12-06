using Colossal.UI.Binding;
using Game.UI;
using Newtonsoft.Json;

namespace Regions.CS2Integration
{
    /// <summary>
    /// Feeds the in-game Region panel (UI/src/region-panel.tsx): what the region means for the loaded city, as JSON, and a
    /// one-line status. Read only: the panel has no buttons that change anything.
    /// Game UI APIs (1.7.0f1, the same pattern the Road Sign Generator mod on this PC uses with this build):
    /// Game.UI.UISystemBase, AddUpdateBinding(new GetterValueBinding&lt;string&gt;(group, name, getter)) (Colossal.UI.Binding),
    /// registered with UpdateSystem.UpdateAt&lt;RegionUISystem&gt;(SystemUpdatePhase.UIUpdate) (V-05).
    /// </summary>
    public partial class RegionUISystem : UISystemBase
    {
        public const string Group = "RegionsCS2Integration";
        private RegionView? _viewFor;
        private string _json = "";
        /// <summary>Whether the panel is open: kept here so a test command can open it (regions-panel).</summary>
        internal static bool PanelOpen { get; set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            AddUpdateBinding(new GetterValueBinding<string>(Group, "view", () => Json()));
            AddUpdateBinding(new GetterValueBinding<string>(Group, "status", () => Status()));
            AddUpdateBinding(new GetterValueBinding<bool>(Group, "panelOpen", () => PanelOpen));
            AddBinding(new TriggerBinding(Group, "togglePanel", () => PanelOpen = !PanelOpen));
        }

        /// <summary>The view as JSON, serialised again only when the reader has worked out a new one.</summary>
        private string Json()
        {
            var view = CityReaderSystem.Instance?.LastView;
            if (!ReferenceEquals(view, _viewFor))
            {
                _viewFor = view;
                _json = view == null ? "" : System.Text.Encoding.UTF8.GetString(ReadingWriter.Bytes(view));
            }
            return _json;
        }

        private static string Status()
        {
            var reader = CityReaderSystem.Instance;
            var reading = reader?.Last;
            if (reader == null || reading == null) return "No city read yet.";
            var region = reader.Region;
            if (region == null) return $"'{reading.CityName}' is in no region yet. In the sandbox, open Game cities, make a region with this city and save it to the game.";
            var view = reader.LastView;
            return $"'{reading.CityName}' is city '{region.CityId}' of region '{region.Manifest.RegionId}' ({region.Manifest.Cities.Count} cities). " +
                   $"Worked out on game day {view?.GameDays:F1}.";
        }
    }
}
