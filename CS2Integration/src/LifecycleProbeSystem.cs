using Colossal.Serialization.Entities;
using Game;

namespace Regions.CS2Integration
{
    /// <summary>
    /// V-05 probe: proves a system registered with UpdateAt runs, and logs the load lifecycle callbacks
    /// (GameSystemBase.OnGamePreload / OnGameLoadingComplete, checked in the 1.7.0f1 decompile).
    /// It reads nothing from the simulation and writes nothing.
    /// </summary>
    public partial class LifecycleProbeSystem : GameSystemBase
    {
        private const int ReportAfterUpdates = 600;
        private int _updates;
        private bool _reported;

        protected override void OnCreate()
        {
            base.OnCreate();
            Mod.Log.Info("[V-05] LifecycleProbeSystem created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Mod.Log.Info($"[V-05] OnGamePreload purpose={purpose} mode={mode}");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            Mod.Log.Info($"[V-05] OnGameLoadingComplete purpose={purpose} mode={mode}");
        }

        protected override void OnUpdate()
        {
            if (_reported) return;
            if (++_updates < ReportAfterUpdates) return;
            _reported = true;
            Mod.Log.Info($"[V-05] LifecycleProbeSystem.OnUpdate ran {ReportAfterUpdates} times in the UIUpdate phase");
        }
    }
}
