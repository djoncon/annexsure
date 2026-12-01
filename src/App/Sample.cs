using AnnexureTools;

namespace AnnexureTools.App;

/// <summary>
/// Run "Annexsure sample". It writes a folder of invented documents with a filled-in list, builds the bundle
/// from them and opens the result, so that someone new to the program can see what comes out before listing
/// anything of their own. The folder is left in place as a worked example to copy from.
/// </summary>
public static class Sample
{
    public const string FolderName = "Sample bundle (invented documents)";

    /// <param name="folder">Where to put the sample. Null: a new folder beside the program.</param>
    public static int Run(PdfSharpEngine engine, TextWriter output, string? folder, string programFolder, Action<string> openFolder)
    {
        try
        {
            string dir = Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? Path.Combine(programFolder, FolderName) : folder.Trim('"'));
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            {
                output.WriteLine($"There is already something in: {dir}");
                output.WriteLine("Nothing was written. Delete that folder, or name another: Annexsure sample \"path\\new folder\"");
                return 1;
            }
            Directory.CreateDirectory(dir);

            const string affidavit = "0 Affidavit of Alex Sample.pdf";
            var files = new List<string> { "1 Tenancy agreement.pdf", "2 Rent ledger.pdf", "3 Emails with the agent.pdf" };
            SelfTest.MakePdf(Path.Combine(dir, affidavit), 3, 595, 842, 0, "Stand-in for a signed affidavit of three pages");
            SelfTest.MakePdf(Path.Combine(dir, files[0]), 2, 595, 842, 0, "Stand-in for a tenancy agreement");
            SelfTest.MakePdf(Path.Combine(dir, files[1]), 1, 842, 595, 0, "Stand-in for a rent ledger, printed landscape");
            SelfTest.MakePdf(Path.Combine(dir, files[2]), 2, 595, 842, 0, "Stand-in for a chain of emails");
            if (engine.CanRasterise)
            {
                files.Add("4 Photograph, stored sideways by the phone.jpg");
                SelfTest.MakePhoto(Path.Combine(dir, files[3]));
            }
            else
            {
                files.Add("4 Picture.bmp");
                SelfTest.MakeBmp(Path.Combine(dir, files[3]));
            }

            // The list is the one a folder dragged onto the program would get, with the Settings sheet already filled in.
            var filled = new ServiceDefaults();
            filled.Values["Case title"] = "Sample v Example (invented)";
            filled.Values["Deponent"] = "Alex Sample";
            filled.Values["Place"] = "Sydney";
            filled.Values["Date"] = "1 December 2026";
            filled.Values["Heading style"] = "Certificate";
            filled.Values["Output name"] = "Sample bundle";
            filled.Values["Index at front of bundle"] = "Yes";
            string list = Path.Combine(dir, "Bundle list.xlsx");
            ListMaker.Write(list, files, filled, new[] { affidavit });

            output.WriteLine($"Made a sample folder of invented documents: {dir}");
            output.WriteLine("Building the bundle from its list now. Open 'Bundle list.xlsx' in that folder afterwards to see how it was set up.");
            output.WriteLine();
            return Cli.Run(new[] { "build", list }, engine, output, openFolder);
        }
        catch (Exception e) when (e is ToolException || e is IOException || e is UnauthorizedAccessException)
        {
            output.WriteLine($"The sample could not be made: {e.Message}");
            return 1;
        }
    }
}
