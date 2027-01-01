using System;
using System.IO;
using Adk.Utils;
using Sandbox.ModAPI;
using VRage.Utils;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>The player's settings file; see <see cref="SignConfig"/>.</summary>
    public class SignConfigXml
    {
        /// <summary>
        /// Generated sign models go to the mod's folder in the game's Storage folder, not to the world's: for launchers
        /// (on Linux) where the game cannot open files by the world folder's path.
        /// </summary>
        public bool UseLegacyTempPath;
    }

    /// <summary>
    /// Reads the settings from the mod's local storage. The file is written with the defaults when there is none, so
    /// players have something to edit.
    /// </summary>
    internal static class SignConfig
    {
        const string FILE = "DynamicSignConfig.xml";

        public static SignConfigXml Load()
        {
            try
            {
                if (MyAPIGateway.Utilities.FileExistsInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                {
                    using (TextReader reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                        return MyAPIGateway.Utilities.SerializeFromXML<SignConfigXml>(reader.ReadToEnd()) ?? new SignConfigXml();
                }
                var config = new SignConfigXml();
                using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                    writer.Write(MyAPIGateway.Utilities.SerializeToXML(config));
                return config;
            }
            catch (Exception e)
            {
                LogHelper.Log(MyLogSeverity.Warning, "could not use " + FILE + ", the defaults apply: " + e.Message);
                return new SignConfigXml();
            }
        }
    }
}
