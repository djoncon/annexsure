using System.Security.Cryptography;

namespace AnnexureTools;

public sealed record BuildResult(int ExitCode, string? OutputFolder, List<string> Log);

/// <summary>Runs a whole build: check, plan, write the PDFs and the log. Never overwrites and never touches a source file.</summary>
public static class Builder
{
    public const string Version = "2.2.1, December 2026";
    static readonly (int Dpi, int Quality)[] ShrinkSteps = { (150, 72), (130, 62), (110, 52), (96, 46), (80, 40), (72, 35) };

    public static BuildResult Run(string xlsxPath, IPdfEngine engine, bool checkOnly = false, DateTime? now = null)
    {
        var started = now ?? DateTime.Now;
        var log = new List<string> { $"Annexsure {Version} - engine: {engine.Name}", $"Run: {started:d MMMM yyyy HH:mm}", $"List: {xlsxPath}", "" };
        var job = JobReader.Read(xlsxPath);
        var (errors, warnings, sources) = Planner.Check(job, engine);
        // A PDF whose name says it was converted is worth a look against its original, so the log says which they are.
        foreach (var file in job.Front.Select(f => f.File).Concat(job.Annexures.Select(a => a.File)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (Converter.MadeFrom(file) is string kind)
                warnings.Add($"{Path.GetFileName(file.Trim().Trim('"'))} was converted from {kind} (its name says so). Check it against the original, which remains the record.");
        var s = job.Settings;
        BundlePlan? planned = null;
        var assembleLog = new List<string>();
        List<PageOp> bundle = new();
        List<Bookmark> marks = new();
        int annexOffset = 0;
        if (errors.Count == 0)
        {
            // Worked out before anything is written, and for "check" too, so that a replacement that cannot be made is reported with everything else.
            planned = Planner.Plan(job, engine, sources);
            (bundle, marks, annexOffset) = Planner.Assemble(job, planned, planned.Annexures, assembleLog, errors);
        }
        if (warnings.Count > 0) { log.Add("Things to check:"); log.AddRange(warnings.Select(w => "  - " + w)); log.Add(""); }
        if (errors.Count > 0 || planned == null)
        {
            log.Add("Nothing was built. Fix these and run again:");
            log.AddRange(errors.Select(e => "  - " + e));
            return new BuildResult(1, null, log);
        }
        if (checkOnly) { log.Add("Check passed. Nothing was built (check only)."); return new BuildResult(0, null, log); }
        var plan = planned;

        string outDir = Unique(Path.Combine(job.Folder, $"Output {started:yyyy-MM-dd HHmm}"));
        Directory.CreateDirectory(outDir);
        var written = new List<string>();
        var created = new List<string>();      // every file this run started to write, finished or not
        string name = s.OutputName;
        string word = s.AnnexureWord.ToLowerInvariant() + "s";
        void Write(IReadOnlyList<PageOp> pages, IReadOnlyList<Bookmark> bookmarks, string title, string path, bool final = true)
        {
            if (!File.Exists(path)) created.Add(path);
            engine.Write(pages, bookmarks, title, path);
            if (final) written.Add(path);
        }

        try
        {
            // The annexures alone, as they stand in the bundle (so with any replacement pages in place).
            Write(bundle.Skip(annexOffset).ToList(), plan.AnnexBookmarks.Select(b => b with { Level = 1 }).ToList(), $"{name} - {word}", Path.Combine(outDir, $"{name} - {word} only.pdf"));
            Write(plan.Index, Array.Empty<Bookmark>(), $"{name} - index", Path.Combine(outDir, $"{name} - index.pdf"));
            if (plan.SigningPages.Count > 0)
                Write(plan.SigningPages.Select(i => plan.Annexures[i]).ToList(), Array.Empty<Bookmark>(), $"{name} - signing set", Path.Combine(outDir, $"{name} - pages to sign.pdf"));
            string bundlePath = Path.Combine(outDir, $"{name}.pdf");
            Write(bundle, marks, name, bundlePath);

            log.Add("Built:");
            log.AddRange(plan.Log);
            log.AddRange(assembleLog);
            if (plan.SigningPages.Count > 0)
                log.Add($"  Signing set: {plan.SigningPages.Count} page(s) to be signed. After signing, scan them and list them on the 'Replace pages' sheet by {s.AnnexureWord.ToLowerInvariant()} letter, page 1.");

            if (s.SizeLimitMb is double limit)
            {
                long max = (long)(limit * 1024 * 1024);
                if (new FileInfo(bundlePath).Length <= max) log.Add($"  The bundle is already under {limit:0.##} MB; no smaller copy was needed.");
                else if (!engine.CanRasterise) log.Add("  WARNING: the bundle is over the size limit and this computer cannot make a smaller copy.");
                else
                {
                    string smallPath = Path.Combine(outDir, $"{name} - under {limit:0.##}MB.pdf");
                    string trial = smallPath + ".tmp";
                    (int Dpi, int Quality) used = ShrinkSteps[0];
                    long size = 0;
                    foreach (var step in ShrinkSteps)
                    {
                        used = step;
                        var smaller = plan.Annexures.Select(p => p.WithRaster(step.Dpi, step.Quality)).ToList();
                        var (pages, bm, _) = Planner.Assemble(job, plan, smaller);
                        if (File.Exists(trial)) File.Delete(trial);          // only ever a file this run created
                        Write(pages, bm, name, trial, final: false);
                        size = new FileInfo(trial).Length;
                        if (size <= max) break;
                    }
                    File.Move(trial, smallPath);
                    created.Add(smallPath);
                    written.Add(smallPath);
                    log.Add(size > max
                        ? $"  WARNING: the smallest copy is {size / 1048576.0:0.0} MB, still over the {limit:0.##} MB limit. The front documents are not compressed; rescan them at a lower setting or split the bundle."
                        : $"  Size-limited copy: {size / 1048576.0:0.0} MB. Its {s.AnnexureWord.ToLowerInvariant()} pages are pictures at {used.Dpi} dpi (text in them cannot be selected). Check a few pages are still readable.");
                }
            }
        }
        catch
        {
            // Leave nothing half-made behind. Only files this run created are removed, and the folder only if that leaves it empty.
            foreach (var f in created) { try { File.Delete(f); } catch { } }
            try { Directory.Delete(outDir); } catch { }
            throw;
        }

        log.Add("");
        log.Add(plan.FirstPageWasAuto
            ? $"Page numbers start at {plan.FirstPageNumber} (worked out automatically: the page after the last front document). Check this against the {s.DocumentWord}."
            : $"Page numbers start at {plan.FirstPageNumber} (as set in the list).");
        log.Add("");
        log.Add($"{s.AnnexureWord} page numbers:");
        foreach (var r in plan.IndexRows)
            log.Add($"  {r.Letter}: page {r.First}" + (r.First == r.Last ? "" : $" to {r.Last}") + (r.Description.Length > 0 ? $" - {r.Description}" : ""));
        log.Add("");
        log.Add($"Bundle: {bundle.Count} pages.");
        log.Add("");
        log.Add("Files written (with SHA-256 fingerprints):");
        foreach (var f in written)
            log.Add($"  {Path.GetFileName(f)}  {new FileInfo(f).Length / 1048576.0:0.00} MB  {Sha256(f)}");
        log.Add("");
        log.Add($"Before filing: open the bundle and check the first page of each {s.AnnexureWord.ToLowerInvariant()}, the page numbers");
        log.Add($"against the {s.DocumentWord}, and any page that was flattened or replaced.");
        File.WriteAllLines(Path.Combine(outDir, "Build log.txt"), log);
        return new BuildResult(0, outDir, log);
    }

    public static string Unique(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? ".", stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        if (Directory.Exists(path)) { stem = Path.GetFileName(path); ext = ""; }
        for (int n = 2; ; n++)
        {
            string p = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
        }
    }

    public static string Sha256(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
