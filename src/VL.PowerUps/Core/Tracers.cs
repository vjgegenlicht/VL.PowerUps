using System.Collections.Concurrent;
using System.Reactive.Subjects;
using System.Runtime.CompilerServices;
using VL.Lang.Platforms;
using VL.Lang.Symbols;
using VL.Model;

namespace VL.PowerUps.Core;

/// <summary>Prepares vvvv's tracers for many listeners at once.</summary>
static class Tracers
{
    static bool s_isSupported = true;

    /// <summary>
    /// vvvv copies the whole list of a tracer for each element it wasn't asked for before. With thousands of nodes that takes minutes and
    /// makes gigabytes of garbage. This adds all of them with one copy. Afterwards Observe only has to look them up.
    /// </summary>
    public static void Prepare(IEnumerable<Element> elements)
    {
        if (!s_isSupported) return;
        var ids = new Dictionary<uint, List<uint>>();
        foreach (var element in elements)
        {
            if (element.SelfOrDefinitionOrDocumentPatch is not { } patch) continue;
            uint patchId = patch.Identity;
            if (!ids.TryGetValue(patchId, out var list)) ids[patchId] = list = new();
            list.Add(element.Identity);
        }
        foreach (var (patchId, list) in ids)
        {
            if (list.Count < 2) continue; // no gain
            using var tracer = PatchTracer.GetOrAdd(patchId);
            try
            {
                ref var subjects = ref Subjects(tracer);
                var known = subjects;
                if (list.TrueForAll(known.ContainsKey)) continue; // seen before
                var added = new ConcurrentDictionary<uint, Subject<PatchNotification>>(known);
                foreach (var id in list) added.TryAdd(id, new Subject<PatchNotification>());
                if (added.Count > known.Count) subjects = added; // replaced as a whole, the same way vvvv does it
            }
            catch (Exception e) when (e is MissingFieldException or MissingMethodException)
            {
                s_isSupported = false; // another vvvv version: the slower way
                return;
            }
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "FSubjects")]
    static extern ref ConcurrentDictionary<uint, Subject<PatchNotification>> Subjects(PatchTracer tracer);
}
