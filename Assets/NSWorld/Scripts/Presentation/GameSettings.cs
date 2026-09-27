using System;
using System.Collections.Generic;
using NSWorld.Audio;
using NSWorld.Robotics;
using UnityEngine;

namespace NSWorld.Presentation
{
    /// <summary>
    /// The player's preferences — display, graphics, mouse, sound, HUD and the AI dispatcher — persisted in
    /// PlayerPrefs and applied the moment they change, which is what players expect of a settings
    /// screen.
    ///
    /// Static because there is exactly one player and one window per process. Display and quality are
    /// re-applied at start-up only when they were saved and differ from how the player launched: a
    /// needless mode switch on every launch flickers the window and can throw it onto another monitor.
    /// </summary>
    public static class GameSettings
    {
        const string Prefix = "nsworld.settings.";
        const string FullscreenKey = Prefix + "fullscreen";
        const string WidthKey = Prefix + "width";
        const string HeightKey = Prefix + "height";
        const string QualityKey = Prefix + "quality";
        const string SensitivityKey = Prefix + "mouseSensitivity";
        const string ShowHudKey = Prefix + "showHud";
        const string AiDispatcherKey = Prefix + "aiDispatcher";
        const string MasterVolumeKey = Prefix + "masterVolume";
        const string WorldVolumeKey = Prefix + "worldVolume";
        const string UiVolumeKey = Prefix + "uiVolume";

        public const float MinSensitivity = 0.25f;
        public const float MaxSensitivity = 3f;

        static readonly List<Vector2Int> Resolutions = new List<Vector2Int>();

        public static bool Fullscreen { get; set; }

        /// <summary>The chosen resolution; zero means "whatever the player launched with".</summary>
        public static Vector2Int ResolutionSize { get; set; }

        public static int QualityLevel { get; set; }

        /// <summary>A multiplier on the camera rig's authored look speed; 1 is as tuned.</summary>
        public static float MouseSensitivity { get; set; } = 1f;

        public static bool ShowHud { get; set; } = true;
        public static bool AiDispatcher { get; set; } = true;

        /// <summary>Overall sound level, 0–1.</summary>
        public static float MasterVolume { get; set; } = 1f;

        /// <summary>Level of the city itself — ambience, traffic, robots and people — 0–1.</summary>
        public static float WorldVolume { get; set; } = 1f;

        /// <summary>Level of menu sounds, 0–1.</summary>
        public static float UiVolume { get; set; } = 1f;

        /// <summary>
        /// False until <see cref="Load"/> has run. Saving before then would overwrite the player's
        /// preferences with defaults — the smoke test, for one, never loads them.
        /// </summary>
        public static bool IsLoaded { get; private set; }

        /// <summary>The resolution the player sees selected: the saved choice, else the window's size.</summary>
        public static Vector2Int CurrentResolution =>
            ResolutionSize.x > 0 && ResolutionSize.y > 0
                ? ResolutionSize
                : new Vector2Int(Screen.width, Screen.height);

        /// <summary>
        /// Reads saved preferences. The HUD and dispatcher defaults come from the scene, so a player
        /// who never opened Settings gets the scenario as it was authored.
        /// </summary>
        public static void Load(bool defaultShowHud, bool defaultAiDispatcher)
        {
            Fullscreen = Screen.fullScreenMode != FullScreenMode.Windowed;
            ResolutionSize = Vector2Int.zero;
            QualityLevel = QualitySettings.GetQualityLevel();
            MouseSensitivity = 1f;
            ShowHud = defaultShowHud;
            AiDispatcher = defaultAiDispatcher;
            MasterVolume = 1f;
            WorldVolume = 1f;
            UiVolume = 1f;

            try
            {
                Fullscreen = PlayerPrefs.GetInt(FullscreenKey, Fullscreen ? 1 : 0) != 0;
                ResolutionSize = new Vector2Int(PlayerPrefs.GetInt(WidthKey, 0), PlayerPrefs.GetInt(HeightKey, 0));
                QualityLevel = PlayerPrefs.GetInt(QualityKey, QualityLevel);
                MouseSensitivity = PlayerPrefs.GetFloat(SensitivityKey, MouseSensitivity);
                ShowHud = PlayerPrefs.GetInt(ShowHudKey, ShowHud ? 1 : 0) != 0;
                AiDispatcher = PlayerPrefs.GetInt(AiDispatcherKey, AiDispatcher ? 1 : 0) != 0;
                MasterVolume = PlayerPrefs.GetFloat(MasterVolumeKey, MasterVolume);
                WorldVolume = PlayerPrefs.GetFloat(WorldVolumeKey, WorldVolume);
                UiVolume = PlayerPrefs.GetFloat(UiVolumeKey, UiVolume);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[NSWorld] Could not read saved settings, using defaults: {e.Message}");
            }

            int levels = QualitySettings.names.Length;
            QualityLevel = Mathf.Clamp(QualityLevel, 0, Mathf.Max(0, levels - 1));
            MouseSensitivity = Mathf.Clamp(MouseSensitivity, MinSensitivity, MaxSensitivity);
            MasterVolume = Mathf.Clamp01(MasterVolume);
            WorldVolume = Mathf.Clamp01(WorldVolume);
            UiVolume = Mathf.Clamp01(UiVolume);
            IsLoaded = true;
        }

        public static void Save()
        {
            if (!IsLoaded) return;
            try
            {
                PlayerPrefs.SetInt(FullscreenKey, Fullscreen ? 1 : 0);
                PlayerPrefs.SetInt(WidthKey, ResolutionSize.x);
                PlayerPrefs.SetInt(HeightKey, ResolutionSize.y);
                PlayerPrefs.SetInt(QualityKey, QualityLevel);
                PlayerPrefs.SetFloat(SensitivityKey, MouseSensitivity);
                PlayerPrefs.SetInt(ShowHudKey, ShowHud ? 1 : 0);
                PlayerPrefs.SetInt(AiDispatcherKey, AiDispatcher ? 1 : 0);
                PlayerPrefs.SetFloat(MasterVolumeKey, MasterVolume);
                PlayerPrefs.SetFloat(WorldVolumeKey, WorldVolume);
                PlayerPrefs.SetFloat(UiVolumeKey, UiVolume);
                PlayerPrefs.Save();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[NSWorld] Could not save settings: {e.Message}");
            }
        }

        /// <summary>Re-applies saved display and quality settings, but only where they differ.</summary>
        public static void ApplyStartup()
        {
            if (QualitySettings.GetQualityLevel() != QualityLevel) ApplyQuality();

            bool saved;
            try { saved = PlayerPrefs.HasKey(FullscreenKey); }
            catch (Exception) { saved = false; }
            if (!saved) return;

            bool modeDiffers = (Screen.fullScreenMode != FullScreenMode.Windowed) != Fullscreen;
            bool sizeDiffers = ResolutionSize.x > 0 && ResolutionSize.y > 0 &&
                               (Screen.width != ResolutionSize.x || Screen.height != ResolutionSize.y);
            if (modeDiffers || sizeDiffers) ApplyDisplay();
        }

        /// <summary>
        /// Borderless fullscreen rather than exclusive: alt-tab is instant and it is what players of a
        /// sim running in the background expect. Without a chosen resolution, fullscreen uses the
        /// desktop's and a window keeps its size — or takes three quarters of the desktop when
        /// leaving fullscreen, so it does not come back as a borderless-looking full-size window.
        /// </summary>
        public static void ApplyDisplay()
        {
            FullScreenMode mode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            Vector2Int size = ResolutionSize;

            if (size.x <= 0 || size.y <= 0)
            {
                Resolution desktop = Screen.currentResolution;
                if (Fullscreen)
                    size = new Vector2Int(desktop.width, desktop.height);
                else if (Screen.fullScreenMode == FullScreenMode.Windowed)
                    size = new Vector2Int(Screen.width, Screen.height);
                else
                    size = new Vector2Int(Mathf.RoundToInt(desktop.width * 0.75f),
                        Mathf.RoundToInt(desktop.height * 0.75f));
            }

            Screen.SetResolution(size.x, size.y, mode);
        }

        public static void ApplyQuality()
        {
            if (QualitySettings.names.Length == 0) return;
            QualitySettings.SetQualityLevel(QualityLevel, true);
        }

        /// <summary>Pushes the gameplay-side settings into whichever systems are present.</summary>
        public static void ApplyGameplay(SimulationCameraRig rig, SimulationHud hud, LlmDispatcher dispatcher)
        {
            if (rig != null) rig.LookSensitivityScale = MouseSensitivity;
            if (hud != null) hud.Visible = ShowHud;
            if (dispatcher != null) dispatcher.DispatcherEnabled = AiDispatcher;
        }

        /// <summary>Pushes the three volume levels into the city's audio mix.</summary>
        public static void ApplyAudio()
        {
            CityAudio.MasterVolume = MasterVolume;
            CityAudio.WorldVolume = WorldVolume;
            CityAudio.UiVolume = UiVolume;
        }

        public static void ToggleFullscreen()
        {
            Fullscreen = !Fullscreen;
            ApplyDisplay();
            Save();
        }

        /// <summary>Distinct screen sizes, smallest first. Refresh rates are deliberately collapsed.</summary>
        public static IReadOnlyList<Vector2Int> AvailableResolutions()
        {
            if (Resolutions.Count == 0) RefreshResolutions();
            return Resolutions;
        }

        public static void RefreshResolutions()
        {
            Resolutions.Clear();
            Resolution[] all = Screen.resolutions;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].width < 800 || all[i].height < 600) continue;
                var size = new Vector2Int(all[i].width, all[i].height);
                if (!Resolutions.Contains(size)) Resolutions.Add(size);
            }

            Resolution desktop = Screen.currentResolution;
            var native = new Vector2Int(desktop.width, desktop.height);
            if (native.x > 0 && native.y > 0 && !Resolutions.Contains(native)) Resolutions.Add(native);

            Resolutions.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        }

        /// <summary>Steps to the next or previous resolution (wrapping) and applies it.</summary>
        public static void StepResolution(int direction)
        {
            IReadOnlyList<Vector2Int> list = AvailableResolutions();
            if (list.Count == 0 || direction == 0) return;

            int index = -1;
            Vector2Int current = CurrentResolution;
            for (int i = 0; i < list.Count; i++)
                if (list[i] == current) { index = i; break; }

            index = index < 0
                ? (direction > 0 ? 0 : list.Count - 1)
                : (index + direction + list.Count) % list.Count;

            ResolutionSize = list[index];
            ApplyDisplay();
            Save();
        }

        public static void StepQuality(int direction)
        {
            int levels = QualitySettings.names.Length;
            if (levels == 0 || direction == 0) return;
            QualityLevel = ((QualityLevel + direction) % levels + levels) % levels;
            ApplyQuality();
            Save();
        }
    }
}
