namespace WorldOverhaul.Injector;
internal static class EditorClassificationTests
{
    internal static void Run() {
        foreach(string newline in new[]{"\n","\r\n"})foreach(string old in new[]{"$CATEGORY FENCE","$category_fence","$CATEGORY_FENCE"}) {
            string text=old+" # keep"+newline+"$CATEGORY_OLD // retain"+newline+"$SUBCATEGORY_REGULAR"+newline+"$FUTURE_TOKEN keep"+newline;
            string actual=DefinitionDraft.WithFlag(text,"CATEGORY_","CATEGORY_TEST");
            var d=InfrastructureDefinitions.Directives(actual);
            if(d.Count(v=>v.Key.StartsWith("$CATEGORY_"))!=1||!actual.Contains("$CATEGORY_TEST")||!actual.Contains("# keep")||!actual.Contains("// retain")||!actual.Contains("$SUBCATEGORY_REGULAR")||!actual.Contains("$FUTURE_TOKEN keep"))throw new IOException("Classification replacement failed.");
            var source=new InfrastructureDefinition("test.ini","Test","","",false,text);
            var draft=new DefinitionDraft(".","fences",source);
            if(draft.Flag("CATEGORY_")!="CATEGORY_FENCE")throw new IOException("Classification reader mismatch.");
        }
        Console.WriteLine("PASS classification value/suffix forms, mixed case, duplicate removal and unrelated token preservation.");
    }
}
