using System;
using System.IO;
using Acrux.Styling;
using Acrux.Toolkit;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// This mod's connection to the Acrux UI mod, which draws the editor. Optional: without Acrux UI in the world the
    /// sign keeps the LCD text editor. No Acrux type may be touched before <see cref="IsReady"/>: mods load in any
    /// order, so the toolkit may announce itself after this mod's LoadData.
    /// </summary>
    internal static class SignEditorUi
    {
        // A private mod-message channel for the toolkit's reply; mod messages are global, so it is unique to this mod.
        const long TOOLKIT_REPLY_CHANNEL = 7319508826441093271L;
        // Under a folder of this mod's own: every client's style loader is asked in turn and the toolkit caches by path.
        public const string STYLE_SOURCE = "/Data/Gui/Styles/DynamicFloorPlanSign/SignEditor.xaml";

        static MyObjectBuilder_Checkpoint.ModItem _mod;
        static bool _connecting;

        public static bool IsReady { get; private set; }

        public static void Connect(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            if (_connecting || MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated)
                return;
            _mod = mod;
            _connecting = true;
            Ui.ClientName = "Dynamic Floor Plan Sign";
            AcruxUiToolkitClient.Connect(TOOLKIT_REPLY_CHANNEL, OnReady);
        }

        static void OnReady()
        {
            StyleSheet.SourceLoader = LoadModFile;
            StyleSheet.SourceLoadFailed = (source, error) =>
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: skipped style '" + source + "': " + error.Message);
            IsReady = true;
        }

        /// <summary>The editor's stylesheet with a theme seeded from <paramref name="resources"/>; empty when it fails to parse.</summary>
        public static StyleSheet LoadStyles(ResourceDictionary resources)
        {
            try
            {
                return StyleSheet.LoadFromSource(STYLE_SOURCE, resources);
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: could not parse the editor styles: " + e.Message);
                return StyleSheet.Empty;
            }
        }

        // Paths this mod does not have (the toolkit's own themes) return null, so the toolkit serves them.
        static string LoadModFile(string path)
        {
            if (!_connecting || string.IsNullOrEmpty(path))
                return null;
            string relative = path.TrimStart('/');
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(relative, _mod))
                return null;
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(relative, _mod))
                return reader.ReadToEnd();
        }

        public static void Disconnect()
        {
            if (!_connecting)
                return;
            if (IsReady)
            {
                StyleSheet.SourceLoader = null;
                StyleSheet.SourceLoadFailed = null;
            }
            AcruxUiToolkitClient.Disconnect();
            IsReady = false;
            _connecting = false;
            _mod = default(MyObjectBuilder_Checkpoint.ModItem);
        }
    }
}
