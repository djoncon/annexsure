namespace AnnexureTools;

/// <summary>The command line. The Windows program's Main does nothing but call Cli.Run with the real PDF engine.</summary>
public static class Cli
{
    public const string Usage = """
        Annexsure - runs only on this computer; makes no internet connection.

        Drag a 'Bundle list' spreadsheet onto the program to build its bundle.
        Drag a folder onto the program to start a new list from the PDFs and pictures in it.
        Or drag several PDFs and pictures at once to start a list of just those.
        Drag Word documents (.docx) or emails (.eml, .msg) onto the program to turn them into PDFs.

        Or from a command prompt:
          Annexsure build "path\Bundle list.xlsx"          build the bundle
          Annexsure check "path\Bundle list.xlsx"          check the list, build nothing
          Annexsure new-list "path\folder"                 make a pre-filled list from a folder
          Annexsure template "path\folder"                 make a blank list in a folder
          Annexsure convert "path\folder or files"         turn the Word documents and emails there into PDFs
          Annexsure convert "path" --timezone "+10:00"     the same, with the sent times of emails shown in that time zone
                                                           (an offset, a place such as "Australia/Perth", or Windows' name for the zone)
          Annexsure setup                                  make, or find, your service's defaults spreadsheet
          Annexsure sample                                 build a sample bundle from invented documents, to see what comes out
        """;

    /// <param name="openFolder">Called with the output folder after a successful build (the Windows program opens it in Explorer).</param>
    /// <param name="programFolder">Where the program itself is. The service's defaults spreadsheet is kept there. Null: no defaults are used.</param>
    /// <param name="word">Converts Word documents. Null: this computer cannot (the tests, or a build without Windows).</param>
    /// <param name="mail">Draws emails as PDFs. Null: this computer cannot.</param>
    /// <summary>
    /// Runs the whole program's work and, whatever goes wrong in it, says so in plain words and gives code 3, so that the
    /// program can end in the ordinary way with its window still open on the message. The commands deal with their own
    /// failures; this is for what lies outside them (starting the PDF engine, the self-test, the sample). It cannot help
    /// where Windows ends the program outright, which is why nothing in the program may follow a file deeper and deeper.
    /// </summary>
    public static int Guarded(Func<int> run, TextWriter output)
    {
        try { return run(); }
        catch (Exception e) { return Unexpected(e, output); }
    }

    /// <summary>Says, in two lines and without the program's inner workings, that something nobody expected went wrong. Returns code 3.</summary>
    static int Unexpected(Exception e, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine("Stopped by an unexpected error. Your source files have not been changed.");
        output.WriteLine($"What went wrong: {e.GetType().Name}: {MailSymbols.Whole(e.Message.Split('\n')[0].Trim())}");
        return 3;
    }

    public static int Run(string[] args, IPdfEngine engine, TextWriter output, Action<string>? openFolder = null, string? programFolder = null, IWordConverter? word = null, IMailRenderer? mail = null)
    {
        try
        {
            WorkFolder.Sweep();     // removes a working copy left by a conversion that was stopped part-way
            if (args.Length == 0)
            {
                // Started with nothing dragged on, where no defaults have been made yet: make them, so a new service has somewhere to begin.
                if (programFolder != null && !File.Exists(Path.Combine(programFolder, ServiceDefaults.FileName)))
                    return Setup(programFolder, output, null, firstRun: true);
                output.WriteLine(Usage);
                return 2;
            }
            string command = args[0].ToLowerInvariant();
            if (args.Length == 1 && command == "setup") return Setup(programFolder, output, openFolder, firstRun: false);
            string? target = args.Length > 1 ? args[1].Trim('"') : null;

            if (command == "convert")
            {
                var options = new List<string>();
                var targets = new List<string>();
                string? timeZone = null;
                for (int i = 1; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a.StartsWith("--timezone=", StringComparison.OrdinalIgnoreCase)) timeZone = a[11..].Trim('"');
                    else if (a.Equals("--timezone", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) timeZone = args[++i].Trim('"');
                    else if (a.StartsWith("--")) options.Add(a.ToLowerInvariant());
                    else targets.Add(a.Trim('"'));
                }
                if (targets.Count == 0 || options.Any(o => o is not ("--recursive" or "--word-markup-as-final"))) { output.WriteLine(Usage); return 2; }
                var chosen = new ConvertOptions(options.Contains("--recursive"), options.Contains("--word-markup-as-final"));
                chosen = timeZone != null ? chosen with { TimeZone = timeZone } : WithServiceZone(chosen, programFolder, output);
                return Convert(targets, chosen, engine, word, mail, output, openFolder);
            }

            // Dragged Word documents and emails, one or several: convert them.
            if (command is not ("build" or "check" or "new-list" or "template"))
            {
                var documents = args.Select(a => a.Trim('"')).ToList();
                if (documents.All(f => File.Exists(f) && Converter.NeedsConverting(f)))
                    return Convert(documents, WithServiceZone(new ConvertOptions(), programFolder, output), engine, word, mail, output, openFolder);
            }

            // Several dragged PDFs and pictures: start a list of just those.
            if (args.Length > 1 && command is not ("build" or "check" or "new-list" or "template"))
            {
                var dropped = args.Select(a => a.Trim('"')).ToList();
                var odd = dropped.Where(f => !File.Exists(f) || !ListMaker.IsDocument(f)).ToList();
                if (odd.Count > 0)
                {
                    output.WriteLine("To start a list from several files, drag only PDFs and pictures (.pdf, .jpg, .png, .bmp). These are not:");
                    foreach (var f in odd) output.WriteLine("  " + f);
                    output.WriteLine();
                    output.WriteLine("To build a bundle, drag just the one spreadsheet. To turn Word documents or emails into PDFs, drag just those.");
                    return 2;
                }
                var fromFiles = LoadDefaults(programFolder, output);
                string made = ListMaker.FromFiles(dropped, fromFiles);
                output.WriteLine($"Made: {made}");
                SayDefaults(fromFiles, output);
                output.WriteLine($"It lists the {dropped.Count} files you dragged, in name order. Open it, check the order and the descriptions,");
                output.WriteLine("fill in the Settings sheet, save and close it, then drag it onto the program to build the bundle.");
                return 0;
            }

            // A single dragged item: decide by what it is.
            if (args.Length == 1 && command is not ("build" or "check" or "new-list" or "template"))
            {
                target = args[0].Trim('"');
                if (Directory.Exists(target)) command = "new-list";
                else if (File.Exists(target) && Path.GetExtension(target).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)) command = "build";
                else { output.WriteLine($"Not a folder or an .xlsx spreadsheet: {target}"); output.WriteLine(); output.WriteLine(Usage); return 2; }
            }
            if (target == null) { output.WriteLine(Usage); return 2; }

            switch (command)
            {
                case "build":
                case "check":
                {
                    if (!File.Exists(target)) { output.WriteLine($"Spreadsheet not found: {target}"); return 2; }
                    if (Path.GetFileName(target).StartsWith("~$")) { output.WriteLine("That is Excel's temporary lock file. Close the spreadsheet in Excel and drag the real file."); return 2; }
                    var result = Builder.Run(target, engine, checkOnly: command == "check");
                    foreach (var line in result.Log) output.WriteLine(line);
                    if (result.OutputFolder != null)
                    {
                        output.WriteLine();
                        output.WriteLine($"Output folder: {result.OutputFolder}");
                        openFolder?.Invoke(result.OutputFolder);
                    }
                    return result.ExitCode;
                }
                case "new-list":
                {
                    if (!Directory.Exists(target)) { output.WriteLine($"Folder not found: {target}"); return 2; }
                    var unlisted = Directory.GetFiles(target).Where(Converter.NeedsConverting).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    if (!Directory.GetFiles(target).Any(ListMaker.IsDocument))
                    {
                        // A list of nothing helps no one, and looks as if the program had found something. None is made.
                        output.WriteLine($"There is nothing to list: the folder holds no PDFs or pictures, so no list was made. ({target})");
                        if (unlisted.Count > 0)
                        {
                            output.WriteLine();
                            output.WriteLine("It does hold these, which have to be turned into PDFs first:");
                            foreach (var f in unlisted) output.WriteLine("  " + f);
                            output.WriteLine("Drag those files onto the program to convert them. Check each PDF against its original, then move it");
                            output.WriteLine("into this folder and drag the folder onto the program again.");
                            if (unlisted.Any(Converter.IsOlderWordType))
                                output.WriteLine("A .doc or .rtf file has to be opened in Word and saved as a Word Document (.docx) before it can be converted.");
                        }
                        return 0;
                    }
                    var defaults = LoadDefaults(programFolder, output);
                    string path = ListMaker.FromFolder(target, defaults);
                    output.WriteLine($"Made: {path}");
                    SayDefaults(defaults, output);
                    output.WriteLine("Open it, check the order and the descriptions, fill in the Settings sheet, save and close it,");
                    output.WriteLine("then drag it onto the program to build the bundle.");
                    if (unlisted.Count > 0)
                    {
                        output.WriteLine();
                        output.WriteLine("Not on the list, because they have to be turned into PDFs first:");
                        foreach (var f in unlisted) output.WriteLine("  " + f);
                        output.WriteLine("Drag those files onto the program to convert them. Check each PDF against its original, then move it");
                        output.WriteLine("into this folder and add it to the list.");
                        if (unlisted.Any(Converter.IsOlderWordType))
                            output.WriteLine("A .doc or .rtf file has to be opened in Word and saved as a Word Document (.docx) before it can be converted.");
                    }
                    return 0;
                }
                case "template":
                {
                    if (!Directory.Exists(target)) { output.WriteLine($"Folder not found: {target}"); return 2; }
                    string path = Builder.Unique(Path.Combine(target, "Bundle list (blank).xlsx"));
                    var defaults = LoadDefaults(programFolder, output);
                    ListMaker.Write(path, Array.Empty<string>(), defaults);
                    output.WriteLine($"Made: {path}");
                    SayDefaults(defaults, output);
                    return 0;
                }
                default:
                    output.WriteLine(Usage);
                    return 2;
            }
        }
        catch (ToolException e)
        {
            output.WriteLine();
            output.WriteLine($"Stopped: {e.Message}");
            return 1;
        }
        catch (UnauthorizedAccessException e)
        {
            output.WriteLine();
            output.WriteLine($"Stopped: a file or folder could not be written ({e.Message}).");
            return 1;
        }
        catch (IOException e)
        {
            output.WriteLine();
            output.WriteLine($"Stopped: a file is open in another program or could not be read ({e.Message}). Close it and run again.");
            return 1;
        }
        catch (Exception e)
        {
            return Unexpected(e, output);
        }
    }

    /// <summary>The zone for emails' sent times that the service has set in its defaults spreadsheet, if it has set one.</summary>
    static ConvertOptions WithServiceZone(ConvertOptions options, string? programFolder, TextWriter output)
    {
        var defaults = LoadDefaults(programFolder, output);
        return defaults != null && defaults.Values.TryGetValue(ServiceDefaults.TimeZoneSetting, out var zone) && zone.Trim().Length > 0
            ? options with { TimeZone = zone, TimeZoneChosenBy = "set in your service's defaults spreadsheet" }
            : options;
    }

    static int Convert(IReadOnlyList<string> targets, ConvertOptions options, IPdfEngine engine, IWordConverter? word, IMailRenderer? mail, TextWriter output, Action<string>? openFolder)
    {
        var result = Converter.Run(targets, engine, word, options, mail: mail);
        foreach (var line in result.Log) output.WriteLine(line);
        if (result.OutputFolder != null)
        {
            output.WriteLine();
            output.WriteLine($"Output folder: {result.OutputFolder}");
            output.WriteLine("To use a PDF in a bundle, move it into the folder with the bundle's other documents.");
            openFolder?.Invoke(result.OutputFolder);
        }
        else if (result.LogFile != null)
        {
            output.WriteLine();
            output.WriteLine($"Nothing was converted, so no output folder was made. This log is saved as: {result.LogFile}");
        }
        return result.ExitCode;
    }

    /// <summary>Makes the service's defaults spreadsheet beside the program, or says where it already is. Never overwrites it.</summary>
    static int Setup(string? programFolder, TextWriter output, Action<string>? openFolder, bool firstRun)
    {
        if (programFolder == null) { output.WriteLine("Setup works only from the program itself: run Annexsure setup."); return 2; }
        string path = Path.Combine(programFolder, ServiceDefaults.FileName);
        if (File.Exists(path))
        {
            output.WriteLine($"Your service's defaults are in: {path}");
            output.WriteLine("Open that spreadsheet to change them. New lists start from it; lists you already have are not changed.");
            openFolder?.Invoke(programFolder);
            return 0;
        }
        try { ServiceDefaults.Create(programFolder); }
        catch (Exception e) when (firstRun && (e is UnauthorizedAccessException || e is IOException))
        {
            // The program's folder cannot be written to (a read-only share, say). Defaults are optional, so carry on without them.
            output.WriteLine(Usage);
            return 2;
        }
        if (firstRun)
        {
            output.WriteLine("Nothing was dragged onto the program, and it has no defaults spreadsheet yet, so it has made one.");
            output.WriteLine();
        }
        output.WriteLine($"Made: {path}");
        output.WriteLine("It holds the settings and heading wording that every new list starts from. Open it, fill in what your");
        output.WriteLine("service nearly always uses (the place, the heading style, the witness's details), then save and close it.");
        output.WriteLine("You can also leave it as it is: the program then works with its built-in settings.");
        if (firstRun) { output.WriteLine(); output.WriteLine(Usage); }
        openFolder?.Invoke(programFolder);
        return 0;
    }

    /// <summary>Reads the service's defaults, if there are any. A defaults spreadsheet that cannot be read never stops a list being made.</summary>
    static ServiceDefaults? LoadDefaults(string? programFolder, TextWriter output)
    {
        try
        {
            var defaults = ServiceDefaults.Load(programFolder);
            if (defaults == null) return null;
            foreach (var warning in defaults.Warnings) output.WriteLine($"Defaults: {warning}");
            return defaults;
        }
        catch (Exception e) when (e is ToolException || e is IOException || e is UnauthorizedAccessException)
        {
            output.WriteLine($"The defaults spreadsheet could not be read ({e.Message}), so the built-in settings are used.");
            return null;
        }
    }

    static void SayDefaults(ServiceDefaults? defaults, TextWriter output)
    {
        if (defaults != null) output.WriteLine($"Its settings start from your service's defaults ({defaults.Location}).");
    }
}
