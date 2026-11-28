using System;
using System.Collections.Generic;
using System.Globalization;
using Adk.Mvvm;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The text boxes at the end of a view model's sliders (as the LCD mod's settings rows): each shows its slider's
    /// value and takes a typed one, applied as soon as it reads as a number and clamped to the slider's range. What is
    /// being typed is kept while it still means the current value ("1." for 1, "07" for 7). A value changed elsewhere
    /// (the slider, a drag on the canvas, another selection) re-raises its box.
    /// </summary>
    internal sealed class SliderInputs
    {
        sealed class Entry
        {
            public string InputProperty;
            public float Minimum, Maximum;
            /// <summary>Shown value per model value (design units shown as millimetres: 0.1).</summary>
            public float DisplayScale = 1f;
            public Func<float> Get;
            public Action<float> Set;
            public string Typed = string.Empty;
        }

        readonly ObservableObject _owner;
        readonly Dictionary<string, Entry> _byValue = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly Dictionary<string, Entry> _byInput = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public SliderInputs(ObservableObject owner)
        {
            _owner = owner;
            owner.PropertyChanged += OnPropertyChanged;
        }

        /// <summary>
        /// A box for the slider bound to <paramref name="valueProperty"/>, read and written through
        /// <paramref name="get"/> and <paramref name="set"/>; minimum and maximum as the slider's in the view.
        /// </summary>
        public void Add(string valueProperty, string inputProperty, float minimum, float maximum, Func<float> get,
            Action<float> set, float displayScale = 1f)
        {
            var entry = new Entry
            {
                InputProperty = inputProperty, Minimum = minimum, Maximum = maximum, Get = get, Set = set,
                DisplayScale = displayScale
            };
            _byValue[valueProperty] = entry;
            _byInput[inputProperty] = entry;
        }

        public string Text(string inputProperty)
        {
            Entry entry;
            if (!_byInput.TryGetValue(inputProperty, out entry))
                return string.Empty;
            float value = entry.Get() * entry.DisplayScale;
            float typed;
            return TryParse(entry.Typed, out typed) && Math.Abs(typed - value) < 1e-3f ? entry.Typed : Format(value);
        }

        public void Edit(string inputProperty, string text)
        {
            Entry entry;
            if (!_byInput.TryGetValue(inputProperty, out entry))
                return;
            entry.Typed = text ?? string.Empty;
            float typed;
            if (TryParse(entry.Typed, out typed))
                entry.Set(MathHelper.Clamp(typed / entry.DisplayScale, entry.Minimum, entry.Maximum));
            _owner.RaisePropertyChanged<string>(entry.InputProperty);
        }

        void OnPropertyChanged(ObservableObject sender, string property)
        {
            Entry entry;
            if (property != null && _byValue.TryGetValue(property, out entry))
                _owner.RaisePropertyChanged<string>(entry.InputProperty);
        }

        static bool TryParse(string text, out float value)
        {
            return float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                out value);
        }

        static string Format(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
