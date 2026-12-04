using System.Text;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;
internal static class InfrastructureCopy
{
    private static Regex Directive(string key) => new(@"^(?<prefix>[ \t]*\$"+key+@"[ \t]+)(?<value>""[^""\r\n]*""|[^\s#]+)(?<tail>[^\r\n]*)(?=\r?$)",RegexOptions.Multiline|RegexOptions.IgnoreCase);
    internal static string Create(string root,string family,InfrastructureDefinition source,CancellationToken token=default)
    {
        if(source.Error!=null)throw new IOException(source.Error);
        string familyRoot=Configuration.Within(root,family);
        string selected=Configuration.Within(familyRoot,Path.GetRelativePath(familyRoot,source.Path));
        if(File.ReadAllText(selected)!=source.Original)throw new IOException("The source definition changed. Reload the family page before copying it.");
        var identity=Directive("INTERNAL_NAME").Matches(source.Original);
        var display=Directive("NAME_STR").Matches(source.Original);
        var directives=InfrastructureDefinitions.Directives(source.Original);
        var names=directives.Where(d=>d.Key=="$NAME").ToArray();
        if(identity.Count!=1||directives.Count(d=>d.Key=="$INTERNAL_NAME")!=1||display.Count>1||
           directives.Count(d=>d.Key=="$NAME_STR")!=display.Count||
           (display.Count==0&&(names.Length!=1||!int.TryParse(names[0].Value,out int nameId)||nameId<0)))
            throw new IOException("The source needs one $INTERNAL_NAME and either one $NAME_STR or a numeric $NAME.");
        string displayName=display.Count==1?display[0].Groups["value"].Value.Trim('"'):source.Name;
        if(string.IsNullOrWhiteSpace(displayName)||displayName.Any(char.IsControl)||displayName.Contains('"'))throw new IOException("The source display name is invalid.");
        string internalName=identity[0].Groups["value"].Value.Trim('"');
        if(!Regex.IsMatch(internalName,@"^[A-Za-z0-9_-]+$")||directives.Single(d=>d.Key=="$INTERNAL_NAME").Value!=internalName)throw new IOException("The source internal name cannot be used as a folder name.");
        if(display.Count==1&&directives.Single(d=>d.Key=="$NAME_STR").Value!=displayName)throw new IOException("The source display name is malformed.");
        // Road IDs follow the visible name, not an unrelated native template ID.
        if(family=="roads") {
            string stem=Regex.Replace(displayName.Normalize(NormalizationForm.FormD).ToLowerInvariant(),@"\p{Mn}","");
            stem=Regex.Replace(stem,@"[^a-z0-9]+","_").Trim('_');
            if(stem.Length==0||!char.IsAsciiLetter(stem[0]))stem="road_"+stem;
            internalName=stem[..Math.Min(stem.Length,60)].TrimEnd('_');
        }
        string sourceFolder=Path.GetDirectoryName(selected)!;
        var parts=Path.GetRelativePath(familyRoot,sourceFolder).Split(Path.DirectorySeparatorChar);
        int tier=Array.FindIndex(parts,p=>p.Equals("native",StringComparison.OrdinalIgnoreCase)||p.Equals("custom",StringComparison.OrdinalIgnoreCase));
        if(tier<0 || tier==parts.Length-1)throw new IOException("Choose a definition in its own native or custom folder.");
        parts[tier]="custom";
        string parent=Configuration.Within(familyRoot,Path.Combine(parts[..^1]));
        var existing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in InfrastructureDefinitions.Families)
            foreach(var d in InfrastructureDefinitions.Read(root,f.Id))
                foreach(Match m in Directive("INTERNAL_NAME").Matches(d.Original))existing.Add(m.Groups["value"].Value.Trim('"'));
        int[] suffixes=Enumerable.Range(0,1000).ToArray();Random.Shared.Shuffle(suffixes);
        string? destination=null,newName=null;
        foreach(int suffix in suffixes) {
            string candidate=internalName+"_"+suffix.ToString("000",System.Globalization.CultureInfo.InvariantCulture);
            string path=Configuration.Within(parent,candidate);
            if(!existing.Contains(candidate) && !Path.Exists(path)) {destination=path;newName=candidate;break;}
        }
        if(destination==null)throw new IOException("All 1,000 copy suffixes are already used for this definition.");
        string copied=Directive("INTERNAL_NAME").Replace(source.Original,m=>m.Groups["prefix"].Value+newName+m.Groups["tail"].Value);
        copied=Directive("NAME_STR").Replace(copied,m=>m.Groups["prefix"].Value+"\""+m.Groups["value"].Value.Trim('"')+" - Copy\""+m.Groups["tail"].Value);
        if(display.Count==0) {
            string nl=source.Original.Contains("\r\n")?"\r\n":"\n";
            copied+=(copied.EndsWith('\n')?"":nl)+"$NAME_STR \""+displayName+" - Copy\""+nl;
        }
        // A custom definition must not claim the source's native type IDs.
        copied=Regex.Replace(copied,@"^[ \t]*\$(?:MAINTYPE|SUBTYPE)\b[^\r\n]*(?:\r?\n|$)","",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        string runtime=Directory.GetParent(root)!.Parent!.FullName;
        string stage=Configuration.Within(runtime,"cache/injector/definition-copy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try {
            void CopyFolder(string folder) {
                token.ThrowIfCancellationRequested();
                Configuration.Within(familyRoot,Path.GetRelativePath(familyRoot,Path.Combine(folder,".check")));
                foreach(var item in Directory.EnumerateFileSystemEntries(folder)) {
                    if((File.GetAttributes(item)&FileAttributes.ReparsePoint)!=0)throw new IOException("Definition folders containing links cannot be copied.");
                    string target=Configuration.Within(stage,Path.GetRelativePath(sourceFolder,item));
                    if(Directory.Exists(item)) {Directory.CreateDirectory(target);CopyFolder(item);}
                    else {
                        token.ThrowIfCancellationRequested();
                        if(item!=selected && Path.GetExtension(item).Equals(".ini",StringComparison.OrdinalIgnoreCase) && Directive("INTERNAL_NAME").IsMatch(File.ReadAllText(item)))
                            throw new IOException("The folder contains more than one definition. Each definition needs its own folder.");
                        File.Copy(item,target,false);
                    }
                }
            }
            CopyFolder(sourceFolder);
            string copiedIni=Configuration.Within(stage,Path.GetFileName(selected));
            using(var reader=new StreamReader(copiedIni,Encoding.UTF8,true)) {
                reader.ReadToEnd();var encoding=reader.CurrentEncoding;
                // Writer must open only after the reader closes.
                reader.Close();
                bool bom=File.ReadAllBytes(copiedIni).AsSpan().StartsWith(new byte[]{239,187,191});
                File.WriteAllText(copiedIni,copied,encoding.CodePage==65001?new UTF8Encoding(bom):encoding);
            }
            if(File.ReadAllText(selected)!=source.Original)throw new IOException("The source definition changed while copying. Please try again.");
            token.ThrowIfCancellationRequested();
            Configuration.Within(familyRoot,Path.GetRelativePath(familyRoot,destination));
            Directory.CreateDirectory(parent);
            Directory.Move(stage,destination);
            return Path.Combine(destination,Path.GetFileName(selected));
        } finally {
            if(Directory.Exists(stage)) {
                string checkedStage=Configuration.Within(runtime,Path.GetRelativePath(runtime,stage));
                Directory.Delete(checkedStage,true);
            }
        }
    }
}
