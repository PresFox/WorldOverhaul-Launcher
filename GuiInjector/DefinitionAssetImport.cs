using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// New definitions have no destination folder yet. Keep selected files detached
// until Save, including material-relative textures, using portable local names.
internal static class DefinitionAssetImport
{
    private static readonly Regex TextureLine=new(@"(?im)^(?<indent>[ \t]*)\$(?<kind>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)[ \t]+(?<slot>\d+)[ \t]+(?<file>""[^""\r\n]+""|[^\s;#]+)(?<tail>[^\r\n]*)",RegexOptions.CultureInvariant);
    internal static string[] Stage(DefinitionDraft draft,IReadOnlyList<string> paths,string? assetRoot=null)
    {
        var pending=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        string Keep(byte[] bytes,string extension) {
            string name="import_"+Convert.ToHexString(SHA256.HashData(bytes))[..24].ToLowerInvariant()+extension.ToLowerInvariant();
            pending[name]=bytes;return name;
        }
        byte[] Read(string path) {
            if(!File.Exists(path))throw new IOException("Selected asset is missing: "+Path.GetFileName(path));
            if(new FileInfo(path).Length>64*1024*1024)throw new IOException("Selected asset exceeds 64 MiB: "+Path.GetFileName(path));
            return File.ReadAllBytes(path);
        }
        string Import(string path) {
            string extension=Path.GetExtension(path);
            if(!extension.Equals(".mtl",StringComparison.OrdinalIgnoreCase))return Keep(Read(path),extension);
            _=Read(path); // Enforce the same bounded read for material text.
            string material=File.ReadAllText(path),folder=Path.GetDirectoryName(path)!;
            material=TextureLine.Replace(material,match=> {
                string kind=match.Groups["kind"].Value;
                // Native media references are installation-relative; keep those intact.
                if(!kind.Contains("MTL",StringComparison.OrdinalIgnoreCase))return match.Value;
                string texture=Path.GetFullPath(Path.Combine(folder,match.Groups["file"].Value.Trim('"')));
                if(assetRoot!=null)texture=Configuration.Within(assetRoot,Path.GetRelativePath(assetRoot,texture));
                if(!Path.GetExtension(texture).Equals(".dds",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Material textures must be DDS files.");
                string name=Keep(Read(texture),".dds");
                return match.Groups["indent"].Value+"$"+kind+" "+match.Groups["slot"].Value+" "+name+match.Groups["tail"].Value;
            });
            return Keep(new UTF8Encoding(false).GetBytes(material),".mtl");
        }
        var names=paths.Select(Import).ToArray();
        foreach(var pair in pending)draft.LayoutAssets[pair.Key]=pair.Value;
        return names;
    }
}
