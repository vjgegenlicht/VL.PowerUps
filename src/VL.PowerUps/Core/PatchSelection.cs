using VL.HDE;
using VL.Lang.PublicAPI;
using VL.Model;
using VL.UI.Forms;

namespace VL.PowerUps.Core;

/// <summary>What is selected in the patch editor. Checking for news only compares a reference.</summary>
public sealed class PatchSelection
{
    SelectionNotification? _latest;

    /// <summary>Fetches the current selection. Returns false if it is still the same. Call on the editor's thread.</summary>
    public bool Update()
    {
        var latest = API.Selection_ForUI.Value;
        if (ReferenceEquals(latest, _latest)) return false;
        _latest = latest;
        return true;
    }

    /// <summary>The elements as they were when they got selected. Look up their current state by identity.</summary>
    public IEnumerable<Element> Elements => _latest?.Selection.OfType<ILiveElement>().Select(e => e.Element).Where(e => e != null) ?? [];
}
