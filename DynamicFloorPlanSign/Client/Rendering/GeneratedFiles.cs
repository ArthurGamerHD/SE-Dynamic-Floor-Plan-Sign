using System;
using System.IO;
using Adk.Utils;
using Sandbox.ModAPI;
using VRage.Library.Utils;
using VRage.Utils;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// The generated models and textures, in the world's own storage folder: the game opens them by absolute path, and
    /// they are deleted when the world unloads. <see cref="SignConfigXml.UseLegacyTempPath"/>, or a world folder that
    /// cannot be found, puts them in the mod's local storage instead. The player's own files (saved signs, settings) are not among them.
    /// </summary>
    internal static class GeneratedFiles
    {
        // The solid textures were once kept in local storage for good.
        static readonly string[] Patterns =
            { "*.mwm", "SignSprite_*.dds", "SignFontMask_*.dds", "SignTint_*.dds", "SignGlyph_*.dds" };

        const string PROBE_PREFIX = "SignStorageProbe_";

        static readonly object Lock = new object();
        static string _root;
        static string _reportedPath;
        static bool _inWorld;

        static Type StorageType
        {
            get { return typeof(DynamicFloorPlanSignSession); }
        }

        /// <summary>Where <see cref="Write"/> would put a file now.</summary>
        public static string PathOf(string fileName)
        {
            lock (Lock)
            {
                FindRoot();
                return Path.Combine(_root, fileName);
            }
        }

        /// <summary>Writes a file; returns the absolute path the game opens it by.</summary>
        public static string Write(string fileName, byte[] data)
        {
            lock (Lock)
            {
                FindRoot();
                using (BinaryWriter writer = _inWorld
                           ? MyAPIGateway.Utilities.WriteBinaryFileInWorldStorage(fileName, StorageType)
                           : MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(fileName, StorageType))
                {
                    writer.Write(data);
                    writer.Flush();
                }
                return Path.Combine(_root, fileName);
            }
        }

        /// <summary>
        /// Deletes every generated file of this world, and those in local storage, where older versions wrote them:
        /// also the ones a crash or another session left behind.
        /// </summary>
        public static void Clear()
        {
            lock (Lock)
            {
                // After a Save As the storage functions reach the new folder only.
                if (_root != null && _inWorld && _reportedPath == MyAPIGateway.Session.CurrentPath)
                    Delete(_root, MyAPIGateway.Utilities.DeleteFileInWorldStorage);
                Delete(LocalRoot(), MyAPIGateway.Utilities.DeleteFileInLocalStorage);
                _root = null;
                _reportedPath = null;
                _inWorld = false;
            }
        }

        static string LocalRoot()
        {
            return StorageFolder(MyAPIGateway.Utilities.GamePaths.UserDataPath);
        }

        static string StorageFolder(string parent)
        {
            return Path.Combine(parent, "Storage", MyAPIGateway.Utilities.GamePaths.ModScopeName);
        }

        // The storage functions do not say where they write, and it is not always below Session.CurrentPath: until the
        // first save, the game makes the folder's name from the world's name. So a file is written and looked for. Save
        // As changes the folder during a session.
        static void FindRoot()
        {
            string reported = MyAPIGateway.Session.CurrentPath;
            if (_root != null && _reportedPath == reported)
                return;

            if (SignConfig.Load().UseLegacyTempPath)
            {
                _inWorld = false;
                _root = LocalRoot();
                _reportedPath = reported;
                LogHelper.Log(MyLogSeverity.Info, "UseLegacyTempPath is on, sign models are written to " + _root);
                return;
            }

            string probe = PROBE_PREFIX + DateTime.UtcNow.Ticks.ToString("X") + ".txt";
            string root = null;
            try
            {
                using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInWorldStorage(probe, StorageType))
                    writer.Write(probe);
                string saves = MyAPIGateway.Utilities.GamePaths.SavesPath;
                root = FolderOf(probe, StorageFolder(reported)) ??
                       FolderOf(probe, StorageFolder(Path.Combine(saves, (MyAPIGateway.Session.Name ?? string.Empty).Replace(':', '-')))) ??
                       FolderOf(probe, saves);
                MyAPIGateway.Utilities.DeleteFileInWorldStorage(probe, StorageType);
            }
            catch (Exception e)
            {
                LogHelper.Log(MyLogSeverity.Warning, "the world's storage folder is not usable: " + e);
            }

            _inWorld = root != null;
            _root = root ?? LocalRoot();
            _reportedPath = reported;
            LogHelper.Log(_inWorld ? MyLogSeverity.Info : MyLogSeverity.Warning, _inWorld
                ? "sign models are written to " + _root
                : "the world's storage folder was not found, sign models are written to " + _root);
        }

        static string FolderOf(string fileName, string folder)
        {
            try
            {
                string[] files = PathUtils.GetFilesRecursively(folder, fileName);
                return files == null || files.Length == 0 ? null : Path.GetDirectoryName(files[0]);
            }
            catch (Exception)
            {
                // No such folder.
                return null;
            }
        }

        static void Delete(string root, Action<string, Type> delete)
        {
            foreach (string pattern in Patterns)
            {
                string[] files;
                try
                {
                    files = PathUtils.GetFilesRecursively(root, pattern) ?? new string[0];
                }
                catch (Exception)
                {
                    // No such folder.
                    return;
                }
                foreach (string file in files)
                {
                    try
                    {
                        delete(Path.GetFileName(file), StorageType);
                    }
                    catch (Exception e)
                    {
                        LogHelper.Log(MyLogSeverity.Warning, "failed to delete generated file '" + file + "': " + e);
                    }
                }
            }
        }
    }
}
