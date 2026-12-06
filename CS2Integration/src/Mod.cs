using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace Regions.CS2Integration
{
    /// <summary>
    /// Plan step 11: the mod reads the loaded city and reports. Read only by design (CLAUDE.md): no Harmony patches, no ECS,
    /// money or stock writes, nothing stored in the save. It reads the city once a game day and when it is saved, logs what
    /// it read, and after a save writes the city's figures under ModsData/Regions/_readings (ReadingWriter).
    ///
    /// Game APIs (CS2 1.7.0f1, docs/GAME_HOOKS.md):
    ///   V-05  Game.Modding.IMod.OnLoad(UpdateSystem) / OnDispose(); UpdateSystem.UpdateAt&lt;T&gt;(SystemUpdatePhase);
    ///         GameManager.instance.onGameSaveLoad (saveName, preview, start, success): GameManager.Save raises it with
    ///         start=true before writing and start=false, success when done (both checked in the 1.7.0f1 decompile)
    ///   V-01  Game.Version.current.fullVersion
    ///         Colossal.Logging.LogManager.GetLogger(string), ILog.SetShowsErrorsInUI(bool)
    /// State is static or set in OnLoad: the game creates the mod object without running its constructor.
    /// </summary>
    public sealed class Mod : IMod
    {
        public const string Name = "RegionsCS2Integration";

        // <user data>/Logs/RegionsCS2Integration.log. Errors never pop up in the game.
        public static readonly ILog Log = LogManager.GetLogger(Name).SetShowsErrorsInUI(false);

        private static GameManager? _gameManager;

        public void OnLoad(UpdateSystem updateSystem)
        {
            var version = typeof(Mod).Assembly.GetName().Version;
            Log.Info($"{Name} {version} loading in game {Game.Version.current.fullVersion}. " +
                     "Read only: no Harmony, no game-state writes, nothing stored in saves.");

            StartupSpikes.Run(Log);

            updateSystem.UpdateAt<LifecycleProbeSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<CityReaderSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<RegionUISystem>(SystemUpdatePhase.UIUpdate);
            Log.Info("[V-05] UpdateAt<LifecycleProbeSystem>, UpdateAt<CityReaderSystem>, UpdateAt<RegionUISystem> (UIUpdate) registered");

            _gameManager = GameManager.instance;
            if (_gameManager != null)
            {
                _gameManager.onGameSaveLoad += OnGameSaveLoad;
                Log.Info("[V-05] subscribed to GameManager.onGameSaveLoad");
            }
            else Log.Warn("[V-05] GameManager.instance is null during OnLoad; saves will not write the city's file");
        }

        private static void OnGameSaveLoad(string saveName, string previewUri, bool start, bool success)
        {
            var gm = GameManager.instance;
            Log.Info($"[V-05] onGameSaveLoad saveName='{saveName}' start={start} success={success} " +
                     $"isGameLoading={gm?.isGameLoading} gameMode={gm?.gameMode}");
            var reader = CityReaderSystem.Instance;
            if (reader == null) return;
            if (start) reader.OnSaving(saveName);
            else reader.OnSaved(saveName, success);
        }

        public void OnDispose()
        {
            // Also runs after a failed load: touch only what OnLoad may have set.
            if (_gameManager != null) _gameManager.onGameSaveLoad -= OnGameSaveLoad;
            _gameManager = null;
            Log.Info($"{Name} disposed cleanly (unsubscribed from onGameSaveLoad).");
        }
    }
}
