using SkiaSharp;
using VL.Model;
using VL.PowerUps.Core;
using VL.PowerUps.Minimap;
using WeifenLuo.WinFormsUI.Docking;

namespace VL.PowerUps.TabDeck;

/// <summary>An open tab and the picture of its patch.</summary>
sealed class Tab(DockContent window) : IDisposable
{
    object? _source;
    SKSizeI _size;
    long _drawn;

    public DockContent Window => window;
    public Canvas? Canvas { get; private set; }
    public string Title { get; private set; } = window.Text;
    public string DocumentPath { get; private set; } = "";
    /// <summary>Only the image: the shapes it was made from would keep old versions of the patch in memory.</summary>
    public SKImage? Picture { get; private set; }
    /// <summary>The document has changes that aren't saved.</summary>
    public bool IsUnsaved { get; private set; }

    public string DocumentName => DocumentPath.Length > 0 ? Path.GetFileName(DocumentPath) : "Loading\u2026";

    /// <summary>It shows the main patch, so it is called like the document.</summary>
    public bool IsMain => DocumentPath.Length > 0 && (Title == "Patch" || Title.Equals(DocumentName, StringComparison.OrdinalIgnoreCase)
        || Title.Equals(Path.GetFileNameWithoutExtension(DocumentPath), StringComparison.OrdinalIgnoreCase));

    /// <summary>For the only tab of a document: one name is enough, if it is the main patch.</summary>
    public string NameAlone => DocumentPath.Length == 0 ? Title
        : IsMain ? DocumentName : $"{DocumentName} \u203a {Title}";

    /// <summary>Fetches the current names. Returns true if they changed.</summary>
    public bool Update()
    {
        var before = (Title, DocumentPath, IsUnsaved);
        Canvas = EditorTabs.CanvasOf(window) ?? Canvas;
        DocumentPath = Canvas?.Document.FilePath ?? DocumentPath;
        Title = window.Text.TrimStart('*', ' ', '\u202F');
        IsUnsaved = DocumentPath.Length > 0 && VLSession.Instance?.CurrentSolution?.DocumentMap.TryGetValue(DocumentPath, out var document) == true && !document.IsSaved;
        // Next to the name of the document it is enough to say which view this is
        if (Title.Length == 0) Title = "Patch";
        return before != (Title, DocumentPath, IsUnsaved);
    }

    /// <summary>Whether the patch looks different from its picture.</summary>
    public bool IsOutdated(SKSizeI size) => Canvas is { } canvas && (Picture == null || _size != size || PatchShapes.SourceOf(canvas) != _source);

    /// <summary>When the picture was made.</summary>
    public long Drawn => _drawn;

    public void Draw(SKSizeI size, float dpi)
    {
        if (Canvas is not { } canvas) return;
        var source = PatchShapes.SourceOf(canvas);
        Picture?.Dispose();
        Picture = new MapImage(PatchShapes.Of(source, canvas), size, MapImage.PreviewView, dpi * MapImage.PreviewMarks, true).Image;
        _size = size;
        _source = source;
        _drawn = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public void Forget() => _source = null;

    public void DropPicture()
    {
        Picture?.Dispose();
        Picture = null;
        _source = null;
    }

    public void Dispose() => DropPicture();
}
