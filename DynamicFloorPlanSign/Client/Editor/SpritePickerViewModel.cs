using System;
using System.Collections.Generic;
using Acrux.Core.Input;
using Adk.Mvvm;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>A sprite a layer can take: its atlas name, its display name and the heading it is listed under.</summary>
    internal sealed class SpriteOption
    {
        public string Sprite;
        public string Name;
        public string Group;
    }

    /// <summary>An icon of the icon dialog.</summary>
    public sealed class SpritePickerIcon : ObservableObject
    {
        public string Sprite { get; set; }
        public string Name { get; set; }
        public string Classes { get; set; }
        public ICommand PickCommand { get; set; }
    }

    /// <summary>A heading of the icon dialog and the icons under it that match the search.</summary>
    public sealed class SpritePickerGroup : ObservableObject
    {
        internal readonly List<SpritePickerIcon> All = new List<SpritePickerIcon>();
        IReadOnlyList<SpritePickerIcon> _icons = new SpritePickerIcon[0];
        bool _hasDivider;

        public string Header { get; set; }

        public IReadOnlyList<SpritePickerIcon> Icons
        {
            get { return _icons; }
            internal set { RaiseAndSetIfChanged(ref _icons, value, nameof(Icons)); }
        }

        /// <summary>A line above it: every group but the first one shown.</summary>
        public bool HasDivider
        {
            get { return _hasDivider; }
            internal set { RaiseAndSetIfChanged(ref _hasDivider, value, nameof(HasDivider)); }
        }
    }

    /// <summary>The icon dialog (<see cref="SpritePickerView"/>): the sprites by group, filtered by name.</summary>
    public sealed class SpritePickerViewModel : ObservableObject
    {
        readonly List<SpritePickerGroup> _all = new List<SpritePickerGroup>();
        IReadOnlyList<SpritePickerGroup> _groups = new SpritePickerGroup[0];
        string _searchText = string.Empty;
        bool _isEmpty;

        internal SpritePickerViewModel(List<SpriteOption> options, string selected, Action<string> picked)
        {
            string vanilla = SpriteNames.VanillaGroup;
            foreach (SpriteOption option in options)
            {
                SpritePickerGroup group = _all.Find(g => string.Equals(g.Header, option.Group, StringComparison.OrdinalIgnoreCase));
                if (group == null)
                    _all.Add(group = new SpritePickerGroup { Header = option.Group });
                string sprite = option.Sprite;
                group.All.Add(new SpritePickerIcon
                {
                    Sprite = sprite,
                    Name = option.Name,
                    Classes = string.Equals(sprite, selected, StringComparison.Ordinal) ? "sprite-cell selected" : "sprite-cell",
                    PickCommand = new DelegateCommand(_ => picked(sprite))
                });
            }
            _all.Sort((a, b) =>
            {
                bool first = string.Equals(a.Header, vanilla, StringComparison.OrdinalIgnoreCase);
                bool second = string.Equals(b.Header, vanilla, StringComparison.OrdinalIgnoreCase);
                return first != second
                    ? (first ? -1 : 1)
                    : string.Compare(a.Header, b.Header, StringComparison.CurrentCultureIgnoreCase);
            });
            Filter();
        }

        public string SearchText
        {
            get { return _searchText; }
            set
            {
                if (RaiseAndSetIfChanged(ref _searchText, value ?? string.Empty, nameof(SearchText)))
                    Filter();
            }
        }

        public IReadOnlyList<SpritePickerGroup> Groups
        {
            get { return _groups; }
            private set { RaiseAndSetIfChanged(ref _groups, value, nameof(Groups)); }
        }

        public bool IsEmpty
        {
            get { return _isEmpty; }
            private set { RaiseAndSetIfChanged(ref _isEmpty, value, nameof(IsEmpty)); }
        }

        void Filter()
        {
            string search = _searchText.Trim();
            var groups = new List<SpritePickerGroup>();
            foreach (SpritePickerGroup group in _all)
            {
                List<SpritePickerIcon> icons = search.Length == 0
                    ? group.All
                    : group.All.FindAll(i => i.Name.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
                if (icons.Count == 0)
                    continue;
                group.Icons = icons;
                group.HasDivider = groups.Count > 0;
                groups.Add(group);
            }
            Groups = groups;
            IsEmpty = groups.Count == 0;
        }
    }
}
