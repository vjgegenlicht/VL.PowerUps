using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using VL.Core;
using VL.Core.Viewer.GraphicalEditor;
using VL.Model;

namespace VL.PowerUps.Core;

public readonly partial record struct ActivePatch
{
    static Type? s_linkView;
    static Func<object, IPolygon?>? s_getLine;
    static Func<object, Element?>? s_getElement;

    /// <summary>The links vvvv shows in this patch, with the lines it draws for them. Empty if this vvvv version doesn't tell.</summary>
    public IEnumerable<(Link Link, IPolygon Line)> Links
    {
        get
        {
            if (CurrentView is not { } view || s_elements?.GetValue(view) is not IDictionary map) yield break;
            foreach (var element in map.Values)
            {
                if (element == null || element.GetType() != s_linkView && !IsLinkView(element.GetType())) continue;
                if (s_getElement!(element) is Link { IsReference: false } link && s_getLine!(element) is { Visible: true } line) yield return (link, line);
            }
        }
    }

    static bool IsLinkView(Type type)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        if (s_linkView != null || type.Name != "LinkView" || type.GetProperty("PathBody", any) is not { } line || type.GetProperty("Link", any) is not { } link) return false;
        var view = Expression.Parameter(typeof(object));
        s_getLine = Expression.Lambda<Func<object, IPolygon?>>(Expression.Convert(Expression.Property(Expression.Convert(view, type), line), typeof(IPolygon)), view).Compile();
        s_getElement = Expression.Lambda<Func<object, Element?>>(Expression.Convert(Expression.Property(Expression.Convert(view, type), link), typeof(Element)), view).Compile();
        s_linkView = type;
        return true;
    }

    /// <summary>The instance of the active patch whose values vvvv shows. Null if this vvvv version doesn't tell.</summary>
    public static PatchHandle? Handle => CurrentView is { } view ? s_handle?.GetValue(view) as PatchHandle : null;
}
