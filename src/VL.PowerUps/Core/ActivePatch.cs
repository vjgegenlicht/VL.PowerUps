using System.Collections.Immutable;
using System.Drawing;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using VL.Core;
using VL.Core.View;
using VL.HDE.Forms;
using VL.Model;
using VL.Skia;
using ICanvas = VL.Core.Viewer.GraphicalEditor.ICanvas;

namespace VL.PowerUps.Core;

/// <summary>
/// The patch the user is working in: its model (<see cref="Canvas"/>) and its view (<see cref="View"/>).
/// Both types are public API of vvvv. Only the way to get there is internal
/// (SessionManager.Instance.EditorControl.SelectedCanvasView), so that path is resolved once by reflection,
/// here and nowhere else. If a future vvvv version changes it, power-ups show <see cref="Problem"/> instead of failing.
/// </summary>
public readonly partial record struct ActivePatch(Canvas Canvas, ICanvas View)
{
    static readonly Func<object?>? s_getCanvasView;
    static readonly Func<object, Canvas?>? s_getModel;
    static readonly Func<object, ICanvas?>? s_getView;
    static readonly Func<Canvas, Form?>? s_open; // null if this vvvv version can't
    static readonly FieldInfo? s_elements; // vvvv's views of the elements in a patch
    static readonly PropertyInfo? s_handle; // the instance a view is connected to
    static readonly Action<object, ElementId>? s_select; // null if this vvvv version can't
    static readonly MethodInfo? s_getPatch;

    /// <summary>vvvv's internal view of the active patch and its type, for <see cref="PendingLink"/>.</summary>
    internal static object? CurrentView => s_getCanvasView?.Invoke();
    internal static Type? ViewType { get; }

    /// <summary>Why the active patch can't be read in this vvvv version. Null if all is well.</summary>
    public static string? Problem { get; }

    static ActivePatch()
    {
        try
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            PropertyInfo Property(Type type, string name) => type.GetProperty(name, any) ?? throw new MissingMemberException(type.FullName, name);

            var session = typeof(HDEForm).Assembly.GetType("VL.UI.Forms.SessionManager", throwOnError: true)!;
            var canvasView = Property(Property(session, "EditorControl").PropertyType, "SelectedCanvasView");

            ViewType = canvasView.PropertyType;

            // Compiled once: reading them each frame costs about as much as normal property access.
            s_getCanvasView = Expression.Lambda<Func<object?>>(
                Expression.Property(Expression.Property(Expression.Property(null, Property(session, "Instance")), "EditorControl"), canvasView)).Compile();
            s_getModel = Getter<Canvas>("Canvas");
            s_getView = Getter<ICanvas>("CanvasEditor");

            if (canvasView.DeclaringType!.GetMethod("OpenCanvas", any, [typeof(Canvas), typeof(Element), typeof(bool)]) is { } open)
            {
                var canvas = Expression.Parameter(typeof(Canvas));
                s_open = Expression.Lambda<Func<Canvas, Form?>>(Expression.Call(
                    Expression.Property(Expression.Property(null, Property(session, "Instance")), "EditorControl"),
                    open, canvas, Expression.Constant(null, typeof(Element)), Expression.Constant(true)), canvas).Compile();
            }

            s_select = Selector(ViewType);
            s_getPatch = ViewType.GetMethod("GetPatch", any, [typeof(PointF)]);
            s_elements = ViewType.GetField("ModelToViewMap", any);
            s_handle = ViewType.GetProperty("PatchHandle", any) is { CanWrite: true } handle && handle.PropertyType == typeof(PatchHandle) ? handle : null;

            Func<object, T?> Getter<T>(string name)
            {
                var view = Expression.Parameter(typeof(object));
                var property = Expression.Property(Expression.Convert(view, canvasView.PropertyType), Property(canvasView.PropertyType, name));
                return Expression.Lambda<Func<object, T?>>(Expression.Convert(property, typeof(T)), view).Compile();
            }
        }
        catch (Exception e)
        {
            Problem = $"VL.PowerUps can't read the active patch in this vvvv version ({e.Message})";
        }
    }

    /// <summary>What a click on an element does: it becomes the only selected one, and the editor's other windows get to know.</summary>
    static Action<object, ElementId>? Selector(Type viewType)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var clear = viewType.GetMethod("ClearSelection", any, []);
        var add = viewType.GetMethods(any).FirstOrDefault(m => m.Name == "AddToSelection" && m.GetParameters() is [{ ParameterType: { IsGenericType: false } }]);
        var notify = viewType.GetMethod("FireSelectionChanged", any, []);
        if (clear == null || add == null || notify == null || viewType.GetField("ModelToViewMap", any) is not { } map
            || map.FieldType.GetMethod("TryGetValue") is not { } find) return null;

        var view = Expression.Parameter(typeof(object));
        var id = Expression.Parameter(typeof(ElementId));
        var typed = Expression.Variable(viewType);
        var found = Expression.Variable(map.FieldType.GetGenericArguments()[1]);
        var element = Expression.Variable(add.GetParameters()[0].ParameterType);
        return Expression.Lambda<Action<object, ElementId>>(Expression.Block([typed, found, element],
            Expression.Assign(typed, Expression.Convert(view, viewType)),
            Expression.Call(Expression.Field(typed, map), find, id, found),
            Expression.Assign(element, Expression.TypeAs(found, element.Type)),
            Expression.IfThen(Expression.NotEqual(element, Expression.Constant(null)), Expression.Block(
                Expression.Call(typed, clear),
                Expression.Call(typed, add, element),
                Expression.Call(typed, notify)))), view, id).Compile();
    }

    /// <summary>The patch in the active tab, or null if none is open. Call on the editor's thread.</summary>
    public static ActivePatch? Current
    {
        get
        {
            if (Problem != null || s_getCanvasView!() is not { } canvasView) return null;
            return s_getModel!(canvasView) is { } model && s_getView!(canvasView) is Control { IsDisposed: false } view
                ? new ActivePatch(model, (ICanvas)view)
                : null;
        }
    }

    /// <summary>Shows a patch in its tab, and opens the tab if needed.</summary>
    public static void Open(Canvas canvas) => s_open?.Invoke(canvas);

    /// <summary>
    /// The same, and connects it to one of the instances of the patch: vvvv then shows the values of that one. Returns the tab.
    /// </summary>
    /// <param name="path">The nodes that lead there, the innermost on top.</param>
    public static WeifenLuo.WinFormsUI.Docking.DockContent? Open(Canvas canvas, ImmutableStack<UniqueId>? path)
    {
        var tab = s_open?.Invoke(canvas) as WeifenLuo.WinFormsUI.Docking.DockContent;
        if (path != null && s_handle != null && CurrentView is { } view && s_getModel!(view)?.Identity == canvas.Identity) s_handle.SetValue(view, new PatchHandle(new NodePath(path)));
        return tab;
    }

    /// <summary>Which instance of the active patch vvvv shows: the nodes that lead there, the innermost on top. Null if it isn't connected to one.</summary>
    public static ImmutableStack<UniqueId>? InstancePath =>
        CurrentView is { } view && s_handle?.GetValue(view) is PatchHandle { IsCodePathHandle: true, NodePath.Stack: { IsEmpty: false } path } ? path : null;

    /// <summary>Selects an element of this patch, and nothing else.</summary>
    public void Select(ElementId element)
    {
        if (s_select == null || CurrentView is not { } view || !ReferenceEquals(s_getView!(view), View)) return;
        s_select(view, element);
        View.Draw();
    }

    /// <summary>The names of vvvv's views at a place in the window, for what one can't see in the document: labels, editors. Null if this vvvv version doesn't tell.</summary>
    internal static List<string>? ViewsAt(Control surface, Point place)
    {
        if (CurrentView is not { } view) return null;
        s_pick ??= view.GetType().GetMethods().FirstOrDefault(m => m is { Name: "GetPickPath", IsGenericMethodDefinition: true } && m.GetParameters() is [{ ParameterType: var type }, _] && type == typeof(PointF))?.MakeGenericMethod(typeof(object));
        var scale = 96f / surface.DeviceDpi;
        return s_pick?.Invoke(view, [new PointF(place.X * scale, place.Y * scale), Type.Missing]) is System.Collections.IEnumerable views
            ? views.Cast<object>().Where(v => v != view).Select(v => v.GetType().Name).ToList() : null;
    }

    static MethodInfo? s_pick;

    /// <summary>Lets the user type a name for something new.</summary>
    internal static void EditName(ElementId element)
    {
        if (CurrentView is { } view && s_elements?.GetValue(view) is System.Collections.IDictionary map && map.Contains(element) && map[element] is { } shown)
            shown.GetType().GetMethod("EditLabel", [])?.Invoke(shown, null);
    }

    /// <summary>A new process definition, and one of it at that place.</summary>
    internal static void NewNode(Canvas canvas, PointF place, string name)
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var session = typeof(HDEForm).Assembly.GetType("VL.UI.Forms.SessionManager");
        if (session?.GetProperty("Instance", any)?.GetValue(null) is not { } instance || session.GetProperty("EditorControl", any)?.GetValue(instance) is not { } editor) throw new InvalidOperationException("vvvv has no editor");
        var add = editor.GetType().GetMethod("AddNewPatch", any) ?? throw new InvalidOperationException("This vvvv version can't");
        var way = Enum.Parse(add.GetParameters()[3].ParameterType, "NewNode");
        add.Invoke(editor, [canvas.Document, canvas, place, way, (NameAndVersion?)(NameAndVersion)name, null]);
    }

    /// <summary>All pins, pads and so on that vvvv shows in this patch, where they are and what they belong to.</summary>
    public IEnumerable<IConnectable> Connectables =>
        CurrentView is { } view && s_elements?.GetValue(view) is System.Collections.IDictionary map ? map.Values.OfType<IConnectable>() : [];

    /// <summary>What a new element at this place would belong to: a region, or the patch itself. Null if this vvvv version doesn't tell.</summary>
    public static Patch? PatchAt(PointF place) => CurrentView is { } view ? s_getPatch?.Invoke(view, [place]) as Patch : null;

    public Control Control => (Control)View;

    /// <summary>The size of the patch editor in device independent pixels, the unit its camera works in.</summary>
    public SizeF ViewSize
    {
        get
        {
            var control = Control;
            var dpi = control.DeviceDpi / 96f;
            return new SizeF(control.Width / dpi, control.Height / dpi);
        }
    }

    /// <summary>How long it took to draw the patch the last time.</summary>
    public TimeSpan DrawTime => TimeSpan.FromMicroseconds(Control is SkiaControl control ? control.RenderTime : 0);

    /// <summary>The part of the patch that is visible right now, in patch coordinates.</summary>
    public RectangleF VisibleArea
    {
        get
        {
            var camera = View.Camera;
            var zoom = View.ZoomFactor;
            var size = ViewSize;
            return new RectangleF(-camera.OffsetX / zoom, -camera.OffsetY / zoom, size.Width / zoom, size.Height / zoom);
        }
    }

    /// <summary>Moves the view so that the given point (in patch coordinates) is in its center.</summary>
    public void CenterOn(PointF point)
    {
        var zoom = View.ZoomFactor;
        var size = ViewSize;
        View.PanTo(new PointF(point.X * zoom - size.Width / 2, point.Y * zoom - size.Height / 2));
    }

    /// <summary>Moves the view only if the place isn't well visible already. Calmer than a jump each time.</summary>
    public void BringIntoView(PointF place)
    {
        var area = VisibleArea;
        area.Inflate(-area.Width * 0.12f, -area.Height * 0.12f);
        if (!area.Contains(place) || IsCovered(place)) CenterOn(place);
    }

    /// <summary>Whether another window, maybe the one of a power-up, lies on top of that place.</summary>
    bool IsCovered(PointF place) => WindowFromPoint(Control.PointToScreen(ToClient(place))) != Control.Handle;

    /// <summary>From patch coordinates to the pixels of the patch editor.</summary>
    public Point ToClient(PointF place)
    {
        var area = VisibleArea;
        var scale = View.ZoomFactor * Control.DeviceDpi / 96f;
        return new Point((int)MathF.Round((place.X - area.X) * scale), (int)MathF.Round((place.Y - area.Y) * scale));
    }

    /// <summary>From the pixels of the patch editor to patch coordinates.</summary>
    public PointF ToPatch(Point pixel)
    {
        var area = VisibleArea;
        var scale = View.ZoomFactor * Control.DeviceDpi / 96f;
        return new PointF(area.X + pixel.X / scale, area.Y + pixel.Y / scale);
    }

    [DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);

    /// <summary>Zooms in (factor above 1) or out, keeping the center of the view in place.</summary>
    public void Zoom(float factor)
    {
        var size = ViewSize;
        View.ZoomCamera(factor, new PointF(size.Width / 2, size.Height / 2));
        View.Draw();
    }
}
