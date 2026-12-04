using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed partial class SurfaceLibrary
{
    internal string GameRoot=>gameRoot;
    internal NativeAssetScene NativePreview(SurfaceDraft draft)
    {
        string text=MaterialText(draft);
        string[] paths=[draft.DiffusePath,draft.SpecularPath,draft.BumpPath];
        for(int slot=0;slot<paths.Length;slot++) {
            string path=Path.GetFullPath(paths[slot]).Replace('\\','/');
            text=Regex.Replace(text,@"(?im)^[ \t]*\$TEXTURE(?:_MTL)?[ \t]+"+slot+@"[ \t]+[^\r\n]*",
                _=>"$TEXTURE_MTL "+slot+" \""+path+"\"");
        }
        string owner=draft.Existing?.Folder??draft.CopyFolder??Path.GetDirectoryName(draft.DiffusePath)!;
        float length=draft.OriginalTextureWidth>0?8*Math.Clamp((float)draft.OriginalTextureHeight/draft.OriginalTextureWidth,1,4):16;
        return new([], [new(new("surface",Path.Combine(owner,MaterialName(draft)),
            [new(-4,10.02f,-length/2,0,0),new(4,10.02f,-length/2,1,0),new(4,10.02f,length/2,1,1),new(-4,10.02f,length/2,0,1)],
            [0,2,1,0,3,2]),text)]);
    }
}
