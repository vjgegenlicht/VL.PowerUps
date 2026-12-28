using System.Collections.Immutable;
using VL.Model;
using Message = VL.Lang.Message;

namespace VL.PowerUps.Core;

/// <summary>
/// The latest warnings and errors of one document and of the running patches. These are the same collections
/// the patch editor colors its nodes with. Each is replaced as a whole when something changes,
/// so checking for news only compares references.
/// </summary>
public sealed class PatchMessages
{
    ImmutableArray<Message> _compiler, _user, _editor;

    /// <summary>Fetches the latest messages. Returns false if there is nothing new. Call on the editor's thread.</summary>
    public bool Update(Document document)
    {
        var session = VLSession.Instance;
        // What the editor outlines nodes with. VLSession.LatestMessagesFromCompiler has less: it comes later, and leaves out precompiled documents.
        var compiler = document.Solution.Compilation is { DocumentSymbolsMap: not null } compilation ? compilation.GetDocSymbols(document)?.Messages ?? default : default;
        var user = session?.UserRuntime?.RuntimeMessages ?? default;
        var editor = session?.EditorRuntime?.RuntimeMessages ?? default;
        if (compiler == _compiler && user == _user && editor == _editor) return false;
        (_compiler, _user, _editor) = (compiler, user, editor);
        return true;
    }

    public IEnumerable<Message> All
    {
        get
        {
            if (!_compiler.IsDefault) foreach (var message in _compiler) yield return message;
            if (!_user.IsDefault) foreach (var message in _user) yield return message;
            if (!_editor.IsDefault) foreach (var message in _editor) yield return message;
        }
    }
}
