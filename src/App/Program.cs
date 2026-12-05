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
int code;
try
{
    using var engine = new PdfSharpEngine();
    if (list.Count == 1 && list[0].Equals("selftest", StringComparison.OrdinalIgnoreCase))
        code = SelfTest.Run(engine, Console.Out);
    else if (list.Count is 1 or 2 && list[0].Equals("sample", StringComparison.OrdinalIgnoreCase))
        code = Sample.Run(engine, Console.Out, list.Count == 2 ? list[1] : null, programFolder, open);
    else
        code = Cli.Run(list.ToArray(), engine, Console.Out, open, programFolder, new WordConverter(), new MailRenderer());
}
catch (Exception e)
{
    // Whatever goes wrong, the window stays open until the message has been read.
    Console.WriteLine();
    Console.WriteLine("Stopped by an unexpected error. Your source files have not been changed.");
    Console.WriteLine(e.ToString());
    code = 3;
}
if (pause && !Console.IsInputRedirected)
{
    Console.WriteLine();
    Console.WriteLine("Press Enter to close.");
    Console.ReadLine();
}
return code;
