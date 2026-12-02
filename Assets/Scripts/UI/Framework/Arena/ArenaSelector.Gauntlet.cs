using System.Collections.Generic;

namespace ArenaUI
{
    // GAUNTLET's addition to the vendored selector (kept in its own file so ArenaSelector.cs
    // stays as the kit ships it): choices from code, which may contain commas.
    public partial class ArenaSelector
    {
        /// <summary>Replaces the choices and selects <paramref name="selected"/>, without a change event.</summary>
        public void SetChoices(IReadOnlyList<string> newChoices, int selected)
        {
            bool same = newChoices.Count == _choices.Length;
            for (int i = 0; same && i < _choices.Length; i++)
                same = _choices[i] == newChoices[i];
            if (!same)
            {
                _choices = new string[newChoices.Count];
                for (int i = 0; i < _choices.Length; i++)
                    _choices[i] = newChoices[i];
                Rebuild();
            }
            SetValueWithoutNotify(selected);
        }

        public int ChoiceCount => _choices.Length;
    }
}
