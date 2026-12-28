using System.Linq.Expressions;
using System.Reflection;
using VL.Core.View;
using VL.Lang.View;

namespace VL.PowerUps.Core;

/// <summary>
/// The link that hangs on the mouse while the user draws it. vvvv keeps the pins that accept it in a list, to highlight them.
/// That list is internal, so the path to it is resolved once by reflection, here and nowhere else.
/// If a future vvvv version changes it, there just is never a pending link.
/// </summary>
public readonly record struct PendingLink(object Handler)
{
    static readonly Func<object, object?>? s_getHandler;
    static readonly Func<object, List<IConnectable>>? s_getTargets;
    static readonly Func<object, IConnectable?>? s_getCandidate;
    static readonly Func<object, IConnectable>? s_getStart;
    static readonly Func<object, TempLinkDirection>? s_getDirection;

    static PendingLink()
    {
        if (ActivePatch.ViewType is not { } viewType) return;
        try
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var handler = viewType.GetProperty("ActiveConnectionHandler", any) ?? throw new MissingMemberException(viewType.FullName, "ActiveConnectionHandler");
            var type = handler.PropertyType;
            var targets = Getter<List<IConnectable>>(type, "FAcceptingConnectables");
            s_getCandidate = Getter<IConnectable?>(type, "FConnectionCandidate");
            s_getStart = Getter<IConnectable>(type, "StartView");
            s_getDirection = Getter<TempLinkDirection>(type, "CurrentlyIndicatedLinkDirection");
            s_getTargets = targets;
            s_getHandler = Getter<object?>(viewType, handler.Name); // last: only used if all of them exist
        }
        catch (Exception)
        {
            s_getHandler = null;
        }

        static Func<object, T> Getter<T>(Type type, string name)
        {
            var instance = Expression.Parameter(typeof(object));
            return Expression.Lambda<Func<object, T>>(Expression.Convert(Expression.PropertyOrField(Expression.Convert(instance, type), name), typeof(T)), instance).Compile();
        }
    }

    /// <summary>The link being drawn in the active patch, or null. Call on the editor's thread.</summary>
    public static PendingLink? Current =>
        s_getHandler != null && ActivePatch.CurrentView is { } view && s_getHandler(view) is { } handler ? new PendingLink(handler) : null;

    /// <summary>The pins, pads and so on that accept the link. vvvv changes this list, so don't hold on to it.</summary>
    public List<IConnectable> Targets => s_getTargets!(Handler);
    /// <summary>What the link snapped to and would connect to now.</summary>
    public IConnectable? Candidate => s_getCandidate!(Handler);
    public IConnectable Start => s_getStart!(Handler);
    /// <summary>True if the link is drawn from an input up to an output.</summary>
    public bool IsUpwards => s_getDirection!(Handler) == TempLinkDirection.Up;
}
