using Microsoft.Extensions.DependencyInjection;
using VL.Model;
using Session = VL.HDE.ViewModel.Session;

namespace VL.PowerUps.Summon;

/// <summary>The libraries that are installed. A document can use one after it is added to it, as in vvvv's node browser.</summary>
static class Libraries
{
    static Session? Current => VLSession.Instance?.Services.GetService<Session>();

    public static List<string> Missing(Document document)
    {
        if (Current is not { } session || document.FilePath is not { Length: > 0 } path) return [];
        var used = document.Dependencies.OfType<NugetDependency>().Select(d => d.PackageId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return session.VLPackages.Where(p => !p.IsDeprecated && !used.Contains(p.Id)).Select(p => p.Id).Distinct().ToList();
    }

    public static async Task Add(Document document, string library)
    {
        var session = Current ?? throw new InvalidOperationException("vvvv doesn't tell which libraries there are");
        var package = session.VLPackages.First(p => p.Id == library);
        await VLSession.Instance!.AddOrUpdatePackageReferenceAsync(document.FilePath, library, package.Version);
    }
}
