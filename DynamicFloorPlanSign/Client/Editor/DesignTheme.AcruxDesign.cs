using System;
using System.Collections.Generic;
using Acrux.Styling;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The theme the Rider preview gives the editor's views: <see cref="SignEditorTheme"/> on the LCD mod's default
    /// seed, as a sign without a faction gets in game. Named by <c>AcruxPreviewDesignResources</c> in the project file;
    /// a *.AcruxDesign.cs file, so MDK does not pack it.
    /// </summary>
    public sealed class DesignTheme : IResourceProvider
    {
        Dictionary<string, object> _resources;

        public event Action<string> ResourceChanged
        {
            add { }
            remove { }
        }

        public bool TryGetResource<T>(string key, out T value)
        {
            if (_resources == null)
                _resources = SignEditorTheme.Build(SignEditorTheme.DefaultSeed);
            object resource;
            if (key != null && _resources.TryGetValue(key, out resource) && resource is T)
            {
                value = (T)resource;
                return true;
            }
            value = default(T);
            return false;
        }
    }
}
