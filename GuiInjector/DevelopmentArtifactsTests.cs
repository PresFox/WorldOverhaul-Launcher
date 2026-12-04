namespace WorldOverhaul.Injector;

internal static class DevelopmentArtifactsTests
{
    internal static void Run(string root) {
        root=Path.Combine(root,"development-sync");
        string runtime=Path.Combine(root,"WorldOverhaul"),build=Path.Combine(root,"WorldOverhaul_build");
        void Write(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text);}
        void Check(bool ok,string text){if(!ok)throw new Exception(text);}
        void Reject(Action action){try{action();}catch(Exception ex) when(ex is IOException or InvalidDataException){return;}throw new Exception("Invalid development sync accepted");}
        string config="[loader]\nbinary=ignored.dll\n[package.main]\nbinary=bin/WorldOverhaul.dll\n[component.tool]\nbinary=bin/tools/tool.dll\n[component.third_party]\nbinary=bin/external.dll\n";
        Write(Path.Combine(runtime,"configuration.ini"),config);
        foreach(string name in new[]{"WorldOverhaulLoader","WorldOverhaul"})foreach(string ext in new[]{".dll",".pdb"})Write(Path.Combine(build,"bin/RelWithDebInfo",name+ext),"new "+name+ext);
        Write(Path.Combine(build,"bin/tools/RelWithDebInfo/tool.dll"),"tool dll");Write(Path.Combine(build,"bin/tools/RelWithDebInfo/tool.pdb"),"tool symbols");
        Write(Path.Combine(runtime,"bin/external.dll"),"preserve third party");
        DevelopmentArtifacts.Sync(root,_=>{});
        Check(File.ReadAllText(Path.Combine(runtime,"WorldOverhaulLoader.dll"))=="new WorldOverhaulLoader.dll","Loader synchronization");
        Check(File.ReadAllText(Path.Combine(runtime,"bin/tools/tool.pdb"))=="tool symbols","Nested symbols synchronization");
        Check(File.ReadAllText(Path.Combine(runtime,"bin/external.dll"))=="preserve third party","Missing optional build preservation");
        string package=Path.Combine(runtime,"bin/WorldOverhaul.dll");var unchanged=File.GetLastWriteTimeUtc(package);
        DevelopmentArtifacts.Sync(root,_=>{});Check(File.GetLastWriteTimeUtc(package)==unchanged,"Identical artifact rewritten");
        Write(package,"old");DevelopmentArtifacts.Sync(root,_=>{});Check(File.ReadAllText(package)=="new WorldOverhaul.dll","Hash mismatch not repaired");
        File.Delete(Path.Combine(build,"bin/RelWithDebInfo/WorldOverhaul.pdb"));Write(package,"keep before failed preflight");
        Reject(()=>DevelopmentArtifacts.Sync(root,_=>{}));Check(File.ReadAllText(package)=="keep before failed preflight","Missing required build partially deployed");
        Write(Path.Combine(build,"bin/RelWithDebInfo/WorldOverhaul.pdb"),"symbols");
        Write(Path.Combine(runtime,"configuration.ini"),"[component.bad]\nbinary=../../outside.dll\n");
        Reject(()=>DevelopmentArtifacts.Sync(root,_=>{}));Check(File.ReadAllText(package)=="keep before failed preflight","Invalid path partially deployed");
        Write(Path.Combine(runtime,"configuration.ini"),config);
        Write(Path.Combine(runtime,"WorldOverhaulLoader.dll"),"old loader");
        using(var locked=new FileStream(package,FileMode.Open,FileAccess.Read,FileShare.Read))Reject(()=>DevelopmentArtifacts.Sync(root,_=>{}));
        Check(File.ReadAllText(Path.Combine(runtime,"WorldOverhaulLoader.dll"))=="old loader","Earlier copy not rolled back after locked file");

        // Experimental must never read or synchronize classic package artifacts.
        string experimental=Path.Combine(root,"experimental-fixture");
        string expRuntime=Path.Combine(experimental,"WorldOverhaul");
        string expBuild=DevelopmentArtifacts.BuildRoot(experimental,"experimental");
        Write(Path.Combine(expRuntime,"wo_packages.ini"),"[component.core]\nbinary=bin-exp/wo_core.dll\nenabled=1\n[component.extra]\nbinary=bin-exp/extra.dll\nenabled=0\n");
        Write(Path.Combine(expRuntime,"bin/WorldOverhaul.dll"),"classic preserved");
        foreach(string name in new[]{"WorldOverhaulLoader","wo_core","extra"})foreach(string ext in new[]{".dll",".pdb"})Write(Path.Combine(expBuild,"bin/RelWithDebInfo",name+ext),"experimental "+name+ext);
        DevelopmentArtifacts.Sync(experimental,_=>{},"experimental");
        Check(File.ReadAllText(Path.Combine(expRuntime,"bin-exp/wo_core.dll"))=="experimental wo_core.dll","Experimental core not synchronized");
        Check(File.ReadAllText(Path.Combine(expRuntime,"bin/WorldOverhaul.dll"))=="classic preserved","Experimental launch overwrote classic package");
        File.Delete(Path.Combine(expBuild,"bin/RelWithDebInfo/WorldOverhaulLoader.dll"));
        Write(Path.Combine(experimental,"WorldOverhaul_build/bin/RelWithDebInfo/WorldOverhaulLoader.dll"),"wrong classic loader");
        Reject(()=>DevelopmentArtifacts.Sync(experimental,_=>{},"experimental"));
        Check(File.ReadAllText(Path.Combine(expRuntime,"WorldOverhaulLoader.dll"))=="experimental WorldOverhaulLoader.dll","Experimental fell back to classic loader");
    }
}
