using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

// Minimal section support for rendering.ini; the third-party descriptor remains flat.
internal static class CurrentSettingsText
{
    private static (int Start,int Length,bool Exists) Region(string text,string? section)
    {
        var headers=Regex.Matches(text,@"^[\t ]*\[([^\]\r\n]+)\][\t ]*(?:[#;][^\r\n]*)?\r?$",RegexOptions.Multiline);
        if(section==null)return (0,headers.Count==0?text.Length:headers[0].Index,true);
        var matches=headers.Cast<Match>().Where(m=>m.Groups[1].Value.Trim().Equals(section,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length>1)throw new InvalidDataException("Duplicate section: "+section);
        if(matches.Length==0)return(text.Length,0,false);
        var h=matches[0];int end=headers.Cast<Match>().FirstOrDefault(m=>m.Index>h.Index)?.Index??text.Length;
        return(h.Index+h.Length,end-h.Index-h.Length,true);
    }
    private static Match? Entry(string text,string key)
    {
        var matches=Regex.Matches(text,@"^[\t \uFEFF]*"+Regex.Escape(key)+@"[\t ]*=[\t ]*(?<value>[^\r\n]*?)(?<tail>[\t ]+(?:[#;][^\r\n]*)?|[\t ]*)\r?$",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        int occurrences=Regex.Matches(text,@"^[\t \uFEFF]*"+Regex.Escape(key)+@"(?=[\t =\r\n]|$)",RegexOptions.Multiline|RegexOptions.IgnoreCase).Count;
        if(occurrences!=matches.Count)throw new InvalidDataException("Malformed setting: "+key);
        if(matches.Count>1)throw new InvalidDataException("Duplicate setting: "+key);
        return matches.Count==0?null:matches[0];
    }
    internal static string? Read(string text,string key,string? section=null)
    {
        if(text.Contains('\0'))throw new InvalidDataException("Settings contain NUL.");
        var r=Region(text,section);return Entry(text.Substring(r.Start,r.Length),key)?.Groups["value"].Value;
    }
    internal static string Set(string text,string key,string? value,string? section=null)
    {
        if(value!=null&&value.Any(c=>c is '\r' or '\n' or '\0'))throw new InvalidDataException("Setting must be single-line.");
        var r=Region(text,section);string body=text.Substring(r.Start,r.Length);var m=Entry(body,key);
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        if(m!=null) {
            if(value!=null){var g=m.Groups["value"];return text.Remove(r.Start+g.Index,g.Length).Insert(r.Start+g.Index,value);}
            int length=m.Length;if(m.Index+length<body.Length&&body[m.Index+length]=='\n')length++;
            string ending=m.Value.EndsWith('\r')?"\r":"";if(length>m.Length)ending+="\n";
            string comment=m.Groups["tail"].Value.Trim();
            return text.Remove(r.Start+m.Index,length).Insert(r.Start+m.Index,comment.StartsWith('#')||comment.StartsWith(';')?comment+ending:"");
        }
        if(value==null)return text;
        string addition=(r.Start+r.Length==0||text[r.Start+r.Length-1]=='\n'?"":nl)+(r.Exists?"":"["+section+"]"+nl)+key+"="+value+nl;
        return text.Insert(r.Start+r.Length,addition);
    }
}
