param(
    [Parameter(Mandatory=$true)][string]$LauncherOutput,
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [string]$EnglishCatalogue = (Join-Path $PSScriptRoot '..\..\Localization\Strings.resx')
)
$ErrorActionPreference = 'Stop'
$LauncherOutput = (Resolve-Path -LiteralPath $LauncherOutput).Path
$EnglishCatalogue = (Resolve-Path -LiteralPath $EnglishCatalogue).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$project = Join-Path $OutputDirectory 'UnicodeVerifier.csproj'
$references = @('WorldOverhaul.Injector', 'Avalonia', 'Avalonia.Base', 'Avalonia.Controls', 'Avalonia.Desktop', 'Avalonia.Headless', 'Avalonia.Skia', 'Avalonia.Themes.Fluent')
$referenceXml = ($references | ForEach-Object {
    $path = [Security.SecurityElement]::Escape((Join-Path $LauncherOutput ($_.ToString()+'.dll')))
    '<Reference Include="'+$_+'"><HintPath>'+ $path +'</HintPath></Reference>'
}) -join "`n"
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup>$referenceXml</ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
@'
using System.Globalization;
using System.Resources;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using WorldOverhaul.Injector;

internal static class Verification
{
    [STAThread]
    private static int Main(string[] args)
    {
        string catalogue=args[0], output=args[1];
        const string cyrillic="Русский: Сохранить изменения моста. Українська: Її Єє Іі Ґґ. Беларуская: Ўў. Српски: Ђђ Јј Љљ Њњ Ћћ Џџ. Македонски: Ѓѓ Ѕѕ Ќќ. Ёё";
        var entries=XDocument.Load(catalogue).Root!.Elements("data").ToArray();
        if(entries.Length==0)throw new Exception("English catalogue is empty.");
        var keys=new HashSet<string>(StringComparer.Ordinal);
        var resources=new ResourceManager("WorldOverhaul.Injector.Localization.Strings",typeof(InjectorApp).Assembly);
        foreach(var entry in entries)
        {
            string key=(string)entry.Attribute("name")!, value=(string)entry.Element("value")!;
            if(!keys.Add(key))throw new Exception("Repeated resource key: "+key);
            if(resources.GetString(key,CultureInfo.GetCultureInfo("en"))!=value)throw new Exception("Compiled resource differs: "+key);
            if(resources.GetString(key,CultureInfo.GetCultureInfo("ru-RU"))!=value)throw new Exception("Neutral English fallback differs: "+key);
        }
        var xml=new XDocument(new XElement("root",new XElement("data",new XAttribute("name","Unicode.Probe"),new XElement("value",cyrillic))));
        string roundtrip=Path.Combine(output,"unicode-roundtrip.resx");
        xml.Save(roundtrip);
        if(XDocument.Load(roundtrip).Root!.Element("data")!.Element("value")!.Value!=cyrillic)throw new Exception("Unicode XML round trip failed.");
        if(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(cyrillic))!=cyrillic)throw new Exception("UTF-8 round trip failed.");
        string resourceProbe=Path.Combine(output,"unicode-roundtrip.resources");
        using(var writer=new ResourceWriter(resourceProbe))writer.AddResource("Unicode.Probe",cyrillic);
        using(var set=new ResourceSet(resourceProbe))if(set.GetString("Unicode.Probe")!=cyrillic)throw new Exception("Unicode .resources round trip failed.");

        AppBuilder.Configure<InjectorApp>().UsePlatformDetect().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        var fonts=new List<object>();
        foreach(string family in new[]{"Segoe UI","Georgia","Consolas"})
        {
            var face=new Typeface(family);
            if(!FontManager.Current.TryGetGlyphTypeface(face,out var glyphs))throw new Exception("Typeface unavailable: "+family);
            int fallbackCount=0;
            foreach(var rune in cyrillic.EnumerateRunes().Where(r=>!Rune.IsWhiteSpace(r)).Distinct())
            {
                if(glyphs.TryGetGlyph((uint)rune.Value,out ushort glyph)&&glyph!=0)continue;
                if(!FontManager.Current.TryMatchCharacter(rune.Value,FontStyle.Normal,FontWeight.Normal,FontStretch.Normal,new FontFamily(family),CultureInfo.GetCultureInfo("ru-RU"),out var fallback)||
                    !FontManager.Current.TryGetGlyphTypeface(fallback,out var fallbackGlyphs)||fallbackGlyphs.GetGlyph((uint)rune.Value)==0)
                    throw new Exception($"Missing glyph U+{rune.Value:X4} in {family} and fallback.");
                fallbackCount++;
            }
            fonts.Add(new{family,fallbackCount});
        }
        var shorter=new Button{Content="Save",MinWidth=112,Height=42,HorizontalAlignment=HorizontalAlignment.Left,Classes={"editorAction","roadSaveAction"}};
        var longer=new Button{Content="Сохранить изменения моста",MinWidth=112,Height=42,HorizontalAlignment=HorizontalAlignment.Left,Classes={"editorAction","roadSaveAction"}};
        var content=new StackPanel{Margin=new Thickness(20),Spacing=12,Children={
            new TextBlock{Text="Unicode and expanding-button check",FontSize=20},shorter,longer,
            new TextBlock{Text=cyrillic,TextWrapping=TextWrapping.Wrap,FontSize=16}}};
        var window=new Window{Width=900,Height=300,Content=content};
        window.Show();Dispatcher.UIThread.RunJobs();window.UpdateLayout();
        if(longer.Bounds.Width<=shorter.Bounds.Width||longer.Bounds.Height!=shorter.Bounds.Height)throw new Exception("Long button label did not expand at the same height.");
        using(var bitmap=new RenderTargetBitmap(new PixelSize(900,300),new Vector(96,96)))
        {
            bitmap.Render(window);bitmap.Save(Path.Combine(output,"unicode-smoke.png"));
        }
        var result=new{englishEntries=entries.Length,neutralEnglishFallback=true,utf8RoundTrip=true,resourceRoundTrip=true,fonts,shortButtonWidth=shorter.Bounds.Width,longButtonWidth=longer.Bounds.Width,buttonHeight=longer.Bounds.Height,scope="Headless Avalonia/Skia on this Windows host; no runtime language activation or game/native asset filename proof."};
        File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        window.Close();Console.WriteLine(JsonSerializer.Serialize(result));return 0;
    }
}
'@ | Set-Content -LiteralPath (Join-Path $OutputDirectory 'Program.cs') -Encoding utf8
dotnet build $project -c RelWithDebInfo -p:Optimize=true --nologo -v:minimal
if($LASTEXITCODE -ne 0){throw 'Unicode verifier build failed.'}
$bin=Join-Path $OutputDirectory 'bin\RelWithDebInfo\net8.0'
# Keep the verifier isolated; these are copies of already-built launcher dependencies.
Get-ChildItem -LiteralPath $LauncherOutput -Filter '*.dll' | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $bin $_.Name) -Force}
dotnet (Join-Path $bin 'UnicodeVerifier.dll') $EnglishCatalogue $OutputDirectory
if($LASTEXITCODE -ne 0){throw 'Unicode/resource verification failed.'}
