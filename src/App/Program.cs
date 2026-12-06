using System.Diagnostics;
using AnnexureTools;
using AnnexureTools.App;

// The whole Windows program: hand the arguments to Core with the real PDF engine.
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* names in other alphabets may then show as ? on screen only */ }
var list = args.ToList();
bool pause = !list.Remove("--no-pause");
// The service's defaults spreadsheet, if there is one, sits beside the program.
string programFolder = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
Action<string> open = folder =>
{
    try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); }
    catch { /* opening the folder is a convenience only */ }
};
// Whatever goes wrong in here, Core says so in plain words and the window stays open until the message has been read.
int code = Cli.Guarded(() =>
{
    using var engine = new PdfSharpEngine();
    // 'selftest --no-word' leaves out the part that starts Word.
    if (list.Count is 1 or 2 && list[0].Equals("selftest", StringComparison.OrdinalIgnoreCase) && (list.Count == 1 || list[1].Equals("--no-word", StringComparison.OrdinalIgnoreCase)))
        return SelfTest.Run(engine, Console.Out, withWord: list.Count == 1);
    if (list.Count is 1 or 2 && list[0].Equals("sample", StringComparison.OrdinalIgnoreCase))
        return Sample.Run(engine, Console.Out, list.Count == 2 ? list[1] : null, programFolder, open);
    return Cli.Run(list.ToArray(), engine, Console.Out, open, programFolder, new WordConverter(), new MailRenderer());
}, Console.Out);
if (pause && !Console.IsInputRedirected)
{
    Console.WriteLine();
    Console.WriteLine("Press Enter to close.");
    Console.ReadLine();
}
return code;
