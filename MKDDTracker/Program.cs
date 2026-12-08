using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MKDDTracker.Scraper.Data.Database;
using MKDDTracker.Scraper.Data.Entities;
using MKDDTracker.Scraper.Models;
using MKDDTracker.Scraper.Parsing;
using MKDDTracker.Scraper.Services;
using MKDDTracker.Scraper.Services.EvolutionService;
using MKDDTracker.Scraper.Services.HistoricalImport;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

if (args.Contains(
    "--check-leaderboard-frequencies",
    StringComparer.OrdinalIgnoreCase))
{
    string databasePath = ResolveDatabasePath(args);

    var options2 = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;

    await using var db2 = new MkddDbContext(options2);

    var frequencies = await db2.LeaderboardPerformances
        .AsNoTracking()
        .GroupBy(p => p.Frequency)
        .Select(group => new
        {
            Frequency = group.Key,
            Count = group.Count()
        })
        .ToListAsync();

    foreach (var frequency in frequencies)
    {
        Console.WriteLine(
            $"Fréquence : {frequency.Frequency?.ToString() ?? "Inconnue"} | " +
            $"Performances : {frequency.Count}");
    }

    return;
}

if (args.Contains(
    "--check-leaderboards",
    StringComparer.OrdinalIgnoreCase))
{
    string databasePath = ResolveDatabasePath(args);

    var optionsCheck = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;

    await using var dbbase = new MkddDbContext(optionsCheck);
    Console.WriteLine(
        $"Joueurs : {await dbbase.Players.CountAsync()}");

    Console.WriteLine(
        $"Circuits : {await dbbase.Courses.CountAsync()}");

    Console.WriteLine(
        $"Classements : {await dbbase.LeaderboardPerformances.CountAsync()}");

    Console.WriteLine(
        $"Performances historiques : {await dbbase.HistoricalPerformances.CountAsync()}");

    return;
}

if (args.Contains(
    "--import-leaderboards",
    StringComparer.OrdinalIgnoreCase))
{
    await ImportLeaderboardsAsync(args);
    return;
}

if (args.Contains(
    "--dry-run-leaderboards",
    StringComparer.OrdinalIgnoreCase))
{
    await DryRunLeaderboardsAsync(args);
    return;
}

if (args.Contains(
    "--download-all-leaderboards",
    StringComparer.OrdinalIgnoreCase))
{
    await DownloadAllLeaderboardsAsync();
    return;
}

if (args.Contains(
    "--download-leaderboard",
    StringComparer.OrdinalIgnoreCase))
{
    await DownloadLeaderboardAsync(args);
    return;
}

if (args.Contains(
    "--dry-run-fix-pre2003-dates",
    StringComparer.OrdinalIgnoreCase))
{
    await RunPre2003DateCorrectionAsync(dryRun: true, args);
    return;
}

if (args.Contains(
    "--fix-pre2003-dates",
    StringComparer.OrdinalIgnoreCase))
{
    await RunPre2003DateCorrectionAsync(dryRun: false, args);
    return;
}

if (args.Contains(
    "--diagnose-database-structure",
    StringComparer.OrdinalIgnoreCase))
{
    await DiagnoseDatabaseStructureAsync(args);
    return;
}

if (args.Contains(
    "--diagnose-history-years",
    StringComparer.OrdinalIgnoreCase))
{
    await DiagnoseHistoryYearsAsync(args);
    return;
}

if (args.Contains(
    "--dry-run-modern-history-import",
    StringComparer.OrdinalIgnoreCase))
{
    await RunModernHistoryImportAsync(dryRun: true, args);
    return;
}

if (args.Contains(
    "--import-modern-history",
    StringComparer.OrdinalIgnoreCase))
{
    await RunModernHistoryImportAsync(dryRun: false, args);
    return;
}

if (args.Contains(
    "--analyze-historical-import",
    StringComparer.OrdinalIgnoreCase))
{
    await AnalyzeHistoricalImportAsync(args);
    return;
}

static async Task RunModernHistoryImportAsync(bool dryRun, string[] arguments)
{
    string samplePath = Path.Combine(
        AppContext.BaseDirectory,
        "Samples",
        "luigi-circuit.html");
    string databasePath = ResolveDatabasePath(arguments);

    if (!File.Exists(samplePath))
    {
        Console.Error.WriteLine($"Fichier HTML introuvable : {samplePath}");
        Environment.ExitCode = 1;
        return;
    }

    if (!File.Exists(databasePath))
    {
        Console.Error.WriteLine($"Base introuvable : {databasePath}");
        Environment.ExitCode = 1;
        return;
    }

    IReadOnlyList<MkddPerformance> performances = new MkddCoursePageParser()
        .Parse(await File.ReadAllTextAsync(samplePath));
    string courseName = "Luigi Circuit";
    string? selectedTimeType = GetOptionValue(arguments, "--time-type");
    var dbOptions = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;
    var dbFactory = new PooledDbContextFactory<MkddDbContext>(dbOptions);
    var service = new MkddHistoricalModernImportService(dbFactory);

    Console.WriteLine(dryRun
        ? "=== DRY-RUN IMPORT HISTORIQUE MODERNE ==="
        : "=== IMPORT HISTORIQUE MODERNE ===");
    Console.WriteLine($"HTML   : {samplePath}");
    Console.WriteLine($"Circuit: {courseName}");
    Console.WriteLine($"Base   : {databasePath}");
    string[] sourceTimeTypes = performances
        .Select(performance => performance.TimeType)
        .OfType<string>()
        .Where(timeType => !string.IsNullOrWhiteSpace(timeType))
        .Distinct(StringComparer.Ordinal)
        .ToArray();
    Console.WriteLine($"Type source : {(sourceTimeTypes.Length == 0 ? "absent" : string.Join(", ", sourceTimeTypes))}");
    Console.WriteLine($"Type choisi : {(string.IsNullOrWhiteSpace(selectedTimeType) ? "aucun" : selectedTimeType)}");
    Console.WriteLine("Si le type manque dans la source, préciser --time-type ThreeLap ou --time-type Flap.");
    int[] detectedFrequencies = performances
        .Where(performance => performance.Frequency.HasValue)
        .Select(performance => performance.Frequency.GetValueOrDefault())
        .Distinct()
        .Order()
        .ToArray();
    bool hasUnknownFrequency = performances.Any(performance => !performance.Frequency.HasValue);
    string frequencySummary = detectedFrequencies.Length == 0
        ? "inconnue"
        : string.Join(" / ", detectedFrequencies.Select(frequency => $"{frequency} Hz")) +
          (hasUnknownFrequency ? " (certaines inconnues)" : string.Empty);
    Console.WriteLine($"Fréquence : {frequencySummary}");

    if (dryRun)
    {
        MkddHistoricalModernImportResult result = await service.AnalyzeAsync(
            courseName,
            performances,
            fallbackTimeType: selectedTimeType);
        PrintModernHistoryImportResult(result);
        if (result.Errors.Count > 0)
            Environment.ExitCode = 1;
        return;
    }

    MkddHistoricalModernImportResult plan = await service.AnalyzeAsync(
        courseName,
        performances,
        fallbackTimeType: selectedTimeType);
    PrintModernHistoryImportResult(plan);
    if (plan.Errors.Count > 0)
    {
        Console.Error.WriteLine("Import impossible : le dry-run contient des rejets.");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine("Cette commande écrit dans la base réelle dans une transaction.");
    Console.WriteLine("Tapez exactement IMPORTER pour continuer :");
    if (!string.Equals(Console.ReadLine(), "IMPORTER", StringComparison.Ordinal))
    {
        Console.WriteLine("Import annulé.");
        return;
    }

    MkddHistoricalModernImportResult imported = await service.ImportAsync(
        courseName,
        performances,
        fallbackTimeType: selectedTimeType);
    PrintModernHistoryImportResult(imported);
    Console.WriteLine($"Événements importés : {imported.EventsImported:N0}");
    if (!imported.ImportCompleted)
        Environment.ExitCode = 1;
}

static string? GetOptionValue(
    string[] arguments,
    string optionName)
{
    for (var index = 0;
         index < arguments.Length;
         index++)
    {
        if (!string.Equals(
                arguments[index],
                optionName,
                StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (index + 1 >= arguments.Length ||
            string.IsNullOrWhiteSpace(arguments[index + 1]))
        {
            throw new ArgumentException(
                $"L'option {optionName} nécessite une valeur.");
        }

        return arguments[index + 1];
    }

    return null;
}

static string ResolveDatabasePath(
    string[] arguments)
{
    string? explicitDatabasePath =
        GetOptionValue(
            arguments,
            "--database");

    if (string.IsNullOrWhiteSpace(explicitDatabasePath))
    {
        MkddDatabasePaths
            .EnsureApplicationDataDirectoryExists();

        return MkddDatabasePaths.RealDatabasePath;
    }

    return Path.GetFullPath(
        explicitDatabasePath);
}

static void PrintModernHistoryImportResult(
    MkddHistoricalModernImportResult result)
{
    Console.WriteLine();
    Console.WriteLine($"Performances analysées       : {result.PerformancesAnalyzed:N0}");
    Console.WriteLine($"Séries analysées             : {result.SeriesAnalyzed:N0}");
    Console.WriteLine($"Alias existants              : {result.ExistingAliases:N0}");
    Console.WriteLine($"Alias à créer                 : {result.AliasesToCreate:N0}");
    Console.WriteLine($"Premiers PR détectés         : {result.FirstPrsDetected:N0}");
    Console.WriteLine($"Améliorations détectées      : {result.ImprovementsDetected:N0}");
    Console.WriteLine($"Chronos identiques ignorés   : {result.IdenticalTimesIgnored:N0}");
    Console.WriteLine($"Chronos plus lents ignorés   : {result.SlowerTimesIgnored:N0}");
    Console.WriteLine($"Événements déjà existants   : {result.ExistingEvents:N0}");
    Console.WriteLine($"Événements à créer           : {result.EventsToCreate:N0}");
    Console.WriteLine($"TimeTypeValidation           : {result.TimeTypeValidation}");
    if (!string.IsNullOrWhiteSpace(result.TimeTypeValidationReason))
        Console.WriteLine($"Raison de validation         : {result.TimeTypeValidationReason}");
    Console.WriteLine($"Erreurs/rejets               : {result.Errors.Count:N0}");

    foreach (string error in result.Errors)
        Console.WriteLine($"  - {error}");
}

static async Task RunPre2003DateCorrectionAsync(bool dryRun, string[] arguments)
{
    string databasePath = ResolveDatabasePath(arguments);
    if (!File.Exists(databasePath))
    {
        Console.WriteLine($"Base introuvable : {databasePath}");
        return;
    }

    var options = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;
    await using var db = new MkddDbContext(options);
    var service = new Pre2003DateCorrectionService(db);

    if (dryRun)
    {
        Console.WriteLine("=== DRY-RUN CORRECTION DES DATES PRÉ-2003 ===");
        PrintPre2003DateCorrectionPlan(await service.AnalyzeAsync());
        return;
    }

    Console.WriteLine("=== CORRECTION DES DATES PRÉ-2003 ===");
    Console.WriteLine("Cette commande modifie la base réelle dans une transaction.");
    PrintPre2003DateCorrectionPlan(await service.AnalyzeAsync());
    Console.WriteLine("Tapez exactement CORRIGER pour continuer :");
    if (!string.Equals(Console.ReadLine(), "CORRIGER", StringComparison.Ordinal))
    {
        Console.WriteLine("Correction annulée.");
        return;
    }

    try
    {
        Pre2003DateCorrectionPlan result = await service.CorrectAsync();
        Console.WriteLine("Correction validée.");
        PrintPre2003DateCorrectionPlan(result);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Correction annulée ; transaction annulée : {exception.Message}");
        Environment.ExitCode = 1;
    }
}

static async Task DiagnoseDatabaseStructureAsync(
    string[] arguments)
{
    string? explicitDatabasePath =
        GetOptionValue(
            arguments,
            "--database");

    if (string.IsNullOrWhiteSpace(explicitDatabasePath))
    {
        Console.Error.WriteLine(
            "L'option --database est obligatoire.");

        Environment.ExitCode = 1;
        return;
    }

    string databasePath =
        Path.GetFullPath(
            explicitDatabasePath);

    if (!File.Exists(databasePath))
    {
        Console.Error.WriteLine(
            $"Base introuvable : {databasePath}");

        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine(
        "=== DIAGNOSTIC STRUCTURE BASE ===");

    Console.WriteLine(
        $"Base : {databasePath}");

    Console.WriteLine(
        "Mode lecture seule.");

    Console.WriteLine();

    await using var connection =
        new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={databasePath}");

    await connection.OpenAsync();

    string[] tables =
    [
        "Courses",
        "Players",
        "HistoricalPlayerAliases",
        "HistoricalPerformances",
        "HistoricalPerformanceSources",
        "Snapshots",
        "Performances"
    ];

    foreach (string table in tables)
    {
        await using var existsCommand =
            connection.CreateCommand();

        existsCommand.CommandText =
            """
            SELECT COUNT(*)
            FROM sqlite_master
            WHERE type = 'table'
              AND name = $name;
            """;

        existsCommand.Parameters.AddWithValue(
            "$name",
            table);

        bool exists =
            Convert.ToInt64(
                await existsCommand
                    .ExecuteScalarAsync()) == 1L;

        if (!exists)
        {
            Console.WriteLine(
                $"{table} : ABSENTE");

            continue;
        }

        await using var countCommand =
            connection.CreateCommand();

        countCommand.CommandText =
            $"SELECT COUNT(*) FROM \"{table}\";";

        long count =
            Convert.ToInt64(
                await countCommand
                    .ExecuteScalarAsync());

        Console.WriteLine(
            $"{table} : {count:N0}");
    }

    Console.WriteLine();

    await using var migrationCommand =
        connection.CreateCommand();

    migrationCommand.CommandText =
        """
        SELECT MigrationId
        FROM __EFMigrationsHistory
        ORDER BY MigrationId;
        """;

    await using var reader =
        await migrationCommand
            .ExecuteReaderAsync();

    Console.WriteLine(
        "Migrations appliquées :");

    while (await reader.ReadAsync())
    {
        Console.WriteLine(
            $" - {reader.GetString(0)}");
    }
}

static void PrintPre2003DateCorrectionPlan(Pre2003DateCorrectionPlan plan)
{
    Console.WriteLine($"Performances concernées : {plan.PerformanceCount:N0}");
    Console.WriteLine($"Messages concernés : {plan.Messages.Count:N0}");
    Console.WriteLine($"Sources concernées : {plan.SourceCount:N0}");
    foreach (Pre2003DateCorrectionMessagePlan message in plan.Messages)
    {
        string previousDates = message.PreviousFirstSeenAt.Count == 0
            ? "aucune"
            : string.Join(", ", message.PreviousFirstSeenAt.Select(date =>
                date.ToString("O", CultureInfo.InvariantCulture)));
        Console.WriteLine(
            $"MessageId {message.MessageId} : {previousDates} → " +
            message.CorrectedFirstSeenAt.ToString("O", CultureInfo.InvariantCulture) +
            $" ({message.PerformanceCount:N0} performances, {message.SourceCount:N0} sources)");
    }
}

static string FormatDiagnosticTime(TimeSpan time) =>
    time.ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture);

static string FormatDiagnosticDateTime(DateTimeOffset? date) =>
    date?.ToString("O", CultureInfo.InvariantCulture) ?? "aucune";

static async Task DiagnoseHistoryYearsAsync(
    string[] arguments)
{
    string databasePath = ResolveDatabasePath(arguments);
    if (!File.Exists(databasePath))
    {
        Console.WriteLine($"Base introuvable : {databasePath}");
        return;
    }

    var options = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;
    await using var db = new MkddDbContext(options);

    var performances = await db.HistoricalPerformances
        .AsNoTracking()
        .Select(performance => new
        {
            performance.Id,
            Player = performance.HistoricalPlayerAlias.Player != null
                ? performance.HistoricalPlayerAlias.Player.Name
                : performance.HistoricalPlayerAlias.ExternalName,
            Course = performance.Course.Name,
            performance.TimeType,
            performance.Frequency,
            performance.Time,
            performance.FirstSeenAt,
            performance.SourceSystem,
            performance.DateSource,
            performance.ImportStatus,
            performance.ExternalKey
        })
        .ToListAsync();

    DateTimeOffset? earliest = performances.Count == 0
        ? null
        : performances.Min(performance => performance.FirstSeenAt);
    DateTimeOffset? latest = performances.Count == 0
        ? null
        : performances.Max(performance => performance.FirstSeenAt);

    static int GetUtcYear(DateTimeOffset date) =>
        date.ToUniversalTime().UtcDateTime.Year;

    Console.WriteLine("=== DIAGNOSTIC DES ANNÉES HISTORIQUES ===");
    Console.WriteLine("Mode lecture seule : aucune donnée n'est modifiée.");
    Console.WriteLine($"FirstSeenAt minimum : {FormatDiagnosticDateTime(earliest)}");
    Console.WriteLine($"FirstSeenAt maximum : {FormatDiagnosticDateTime(latest)}");
    Console.WriteLine();

    var before2003 = performances
        .Where(performance => GetUtcYear(performance.FirstSeenAt) < 2003)
        .OrderBy(performance => performance.FirstSeenAt.ToUniversalTime())
        .ThenBy(performance => performance.Id)
        .ToList();
    var yahooPerformanceIds = before2003
        .Where(performance => string.Equals(
            performance.SourceSystem,
            "YahooGroups",
            StringComparison.OrdinalIgnoreCase))
        .Select(performance => performance.Id)
        .ToList();
    var yahooSources = await db.HistoricalPerformanceSources
        .AsNoTracking()
        .Where(source => yahooPerformanceIds.Contains(source.HistoricalPerformanceId))
        .Select(source => new
        {
            source.HistoricalPerformanceId,
            source.MessageId,
            source.PublishedAt,
            source.SourceFile,
            source.OriginalTime,
            source.SourceLine,
            source.ImportStatus
        })
        .ToListAsync();
    var sourcesByPerformance = yahooSources
        .GroupBy(source => source.HistoricalPerformanceId)
        .ToDictionary(group => group.Key, group => group.ToList());

    Console.WriteLine("Performances antérieures au 01/01/2003 (FirstSeenAt UTC)");
    Console.WriteLine("Joueur | Circuit | Type | Fréquence | Chrono | FirstSeenAt | SourceSystem | DateSource | ImportStatus | ExternalKey");
    foreach (var performance in before2003)
    {
        Console.WriteLine(
            $"{performance.Player} | {performance.Course} | {performance.TimeType} | " +
            $"{performance.Frequency?.ToString(CultureInfo.InvariantCulture) ?? "Inconnue"} | " +
            $"{FormatDiagnosticTime(performance.Time)} | " +
            $"{performance.FirstSeenAt.ToString("O", CultureInfo.InvariantCulture)} | " +
            $"{performance.SourceSystem} | {performance.DateSource} | {performance.ImportStatus} | {performance.ExternalKey ?? "aucune"}");

        if (string.Equals(performance.SourceSystem, "YahooGroups", StringComparison.OrdinalIgnoreCase))
        {
            if (sourcesByPerformance.TryGetValue(performance.Id, out var sources) && sources.Count > 0)
            {
                foreach (var source in sources)
                {
                    Console.WriteLine(
                        $"  Source Yahoo | MessageId: {source.MessageId} | " +
                        $"PublishedAt: {FormatDiagnosticDateTime(source.PublishedAt)} | " +
                        $"SourceFile: {source.SourceFile ?? "aucun"} | " +
                        $"OriginalTime: {source.OriginalTime ?? "aucun"} | " +
                        $"SourceLine: {source.SourceLine ?? "aucune"} | ImportStatus: {source.ImportStatus}");
                }
            }
            else
            {
                Console.WriteLine("  Source Yahoo : aucune source associée.");
            }
        }
    }

    if (before2003.Count == 0)
        Console.WriteLine("Aucune performance antérieure au 01/01/2003.");
    Console.WriteLine();

    Console.WriteLine("Performances par année UTC");
    foreach (var yearGroup in performances
                 .GroupBy(performance => GetUtcYear(performance.FirstSeenAt))
                 .OrderBy(group => group.Key))
    {
        Console.WriteLine($"{yearGroup.Key} : {yearGroup.Count():N0}");
    }

    Console.WriteLine();
    Console.WriteLine("Performances par année et SourceSystem (2012 et suivantes, UTC)");
    foreach (var yearGroup in performances
                 .Where(performance => GetUtcYear(performance.FirstSeenAt) >= 2012)
                 .GroupBy(performance => GetUtcYear(performance.FirstSeenAt))
                 .OrderBy(group => group.Key))
    {
        Console.WriteLine($"{yearGroup.Key} :");
        foreach (var sourceGroup in yearGroup
                     .GroupBy(performance => performance.SourceSystem)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"  {sourceGroup.Key} : {sourceGroup.Count():N0}");
        }
    }

    Console.WriteLine();
    Console.WriteLine("20 dernières performances de 2019 (FirstSeenAt UTC)");
    Console.WriteLine("Joueur | Circuit | Type | Fréquence | Chrono | FirstSeenAt | SourceSystem | DateSource | ImportStatus");
    var latest2019 = performances
        .Where(performance => GetUtcYear(performance.FirstSeenAt) == 2019)
        .OrderByDescending(performance => performance.FirstSeenAt.ToUniversalTime())
        .ThenByDescending(performance => performance.Id)
        .Take(20)
        .ToList();

    foreach (var performance in latest2019)
    {
        Console.WriteLine(
            $"{performance.Player} | {performance.Course} | {performance.TimeType} | " +
            $"{performance.Frequency?.ToString(CultureInfo.InvariantCulture) ?? "Inconnue"} | " +
            $"{FormatDiagnosticTime(performance.Time)} | " +
            $"{performance.FirstSeenAt.ToString("O", CultureInfo.InvariantCulture)} | " +
            $"{performance.SourceSystem} | {performance.DateSource} | {performance.ImportStatus}");
    }

    if (latest2019.Count == 0)
        Console.WriteLine("Aucune performance en 2019.");
}

if (args.Contains(
    "--dry-run-historical-import",
    StringComparer.OrdinalIgnoreCase))
{
    await DryRunHistoricalImportAsync(args);
    return;
}

if (args.Contains(
    "--import-historical",
    StringComparer.OrdinalIgnoreCase))
{
    await ImportHistoricalAsync(args);
    return;
}


const string seedDemoArgument = "--seed-demo";
const string resetDemoArgument = "--reset-demo";
const string courseName = "Luigi Circuit";
const string playerName = "Mattilde F";
const string opponentName = "Enzo Vusur";

if (!args.Contains(seedDemoArgument, StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine("MKDDTracker n'ajoute aucune donnée de démonstration au démarrage normal.");
    Console.WriteLine();
    Console.WriteLine("Pour créer ou actualiser la base de démonstration séparée :");
    Console.WriteLine("  dotnet run --project MKDDTracker -- --seed-demo");
    Console.WriteLine();
    Console.WriteLine("Pour la recréer entièrement :");
    Console.WriteLine("  dotnet run --project MKDDTracker -- --seed-demo --reset-demo");
    return;
}

var samplePath = Path.Combine(
    AppContext.BaseDirectory,
    "Samples",
    "luigi-circuit.html");

if (!File.Exists(samplePath))
{
    Console.Error.WriteLine($"Fichier de démonstration introuvable : {samplePath}");
    Environment.ExitCode = 1;
    return;
}

MkddDatabasePaths.EnsureApplicationDataDirectoryExists();
var demoDatabasePath = MkddDatabasePaths.DemoDatabasePath;

if (args.Contains(resetDemoArgument, StringComparer.OrdinalIgnoreCase))
{
    MkddDatabaseFiles.Delete(demoDatabasePath);
}

var options = new DbContextOptionsBuilder<MkddDbContext>()
    .UseSqlite($"Data Source={demoDatabasePath}")
    .Options;

await using var db = new MkddDbContext(options);
var databaseInitializer = new MkddDatabaseInitializer(
    new MkddDatabaseBackupService());
await databaseInitializer.InitializeAsync(
    db,
    demoDatabasePath,
    DatabaseKind.Demo);

var html = await File.ReadAllTextAsync(samplePath);
var performances = new MkddCoursePageParser().Parse(html);

var demoSeeder = new MkddDemoDataSeeder(db);
await demoSeeder.SeedAsync(
    courseName,
    playerName,
    opponentName,
    performances);

Console.WriteLine($"Base de démonstration prête : {demoDatabasePath}");
Console.WriteLine("La base réelle mkddtracker.db n'a pas été modifiée.");

static async Task DryRunHistoricalImportAsync(string[] arguments)
{
    Console.WriteLine(
        "=== DRY-RUN IMPORT HISTORIQUE YAHOO ===");

    Console.WriteLine();

    string projectDirectory =
        Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                ".."));

    string importFile =
        Path.Combine(
            projectDirectory,
            "imports",
            "mkddtracker-import-approved.json");

    if (!File.Exists(importFile))
    {
        Console.WriteLine(
            $"Fichier introuvable : {importFile}");

        return;
    }

    string databasePath =
        ResolveDatabasePath(arguments);


    if (!File.Exists(databasePath))
    {
        Console.WriteLine(
            $"Base introuvable : {databasePath}");

        return;
    }

    Console.WriteLine(
        $"Import : {importFile}");

    Console.WriteLine(
        $"Base   : {databasePath}");

    Console.WriteLine();

    var dbOptions =
        new DbContextOptionsBuilder<MkddDbContext>()
            .UseSqlite(
                $"Data Source={databasePath}")
            .Options;

    await using var db =
        new MkddDbContext(
            dbOptions);

    var service =
        new MkddHistoricalImportDryRunService(
            db);

    HistoricalImportDryRunResult result =
        await service.AnalyzeAsync(
            importFile);

    Console.WriteLine("=== RÉSULTAT ===");
    Console.WriteLine();

    Console.WriteLine(
        $"Entrées JSON              : " +
        $"{result.InputRecordsCount:N0}");

    Console.WriteLine(
        $"Enregistrements invalides : " +
        $"{result.InvalidRecordsCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Schéma historique présent : " +
        $"{result.HistoricalSchemaExists}");

    Console.WriteLine();

    Console.WriteLine(
        $"Circuits déjà présents    : " +
        $"{result.CoursesAlreadyExistingCount:N0}");

    Console.WriteLine(
        $"Circuits à créer          : " +
        $"{result.CoursesToCreateCount:N0}");

    foreach (string courseName
             in result.CoursesToCreate)
    {
        Console.WriteLine(
            $"  - {courseName}");
    }

    Console.WriteLine();

    Console.WriteLine(
        $"Alias existants           : " +
        $"{result.AliasesAlreadyExistingCount:N0}");

    Console.WriteLine(
        $"Alias à créer             : " +
        $"{result.AliasesToCreateCount:N0}");

    Console.WriteLine(
        $"Alias avec joueur moderne : " +
        $"{result.AliasesMatchedToPlayersCount:N0}");

    Console.WriteLine(
        $"Alias sans joueur moderne : " +
        $"{result.AliasesWithoutPlayerCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Performances existantes   : " +
        $"{result.PerformancesAlreadyExistingCount:N0}");

    Console.WriteLine(
        $"Performances à créer      : " +
        $"{result.PerformancesToCreateCount:N0}");

    Console.WriteLine(
        $"Sources à créer           : " +
        $"{result.SourcesToCreateCount:N0}");

    if (result.Errors.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("Erreurs");

        foreach (string error
                 in result.Errors)
        {
            Console.WriteLine(
                $"  - {error}");
        }
    }
}

static async Task ImportLeaderboardsAsync(string[] arguments)
{
    Console.WriteLine("=== IMPORT CLASSEMENTS MKDD ===");

    string databasePath = ResolveDatabasePath(arguments);

    string jsonDirectory = Path.Combine(
        Directory.GetCurrentDirectory(),
        "imports",
        "leaderboards");

    if (!File.Exists(databasePath))
        throw new FileNotFoundException("Base introuvable.", databasePath);

    string[] files = Directory.GetFiles(jsonDirectory, "*.json");

    if (files.Length != 32)
        throw new InvalidOperationException(
            $"32 fichiers attendus, {files.Length} trouvés.");

    // Lire et valider les fichiers avant toute écriture.
    var imports = new List<(
        string CourseName,
        string TimeType,
        List<MkddPerformance> Performances)>();

    var uniqueKeys = new HashSet<(int, string, string, int?)>();

    foreach (string file in files.OrderBy(f => f))
    {
        using JsonDocument document =
            JsonDocument.Parse(await File.ReadAllTextAsync(file));

        JsonElement root = document.RootElement;

        string courseName =
            root.GetProperty("CourseName").GetString()!;

        string timeType =
            root.GetProperty("TimeType").GetString()!;

        var performances = new List<MkddPerformance>();

        foreach (JsonElement element in
            root.GetProperty("Performances").EnumerateArray())
        {
            MkddPerformance performance =
                element.Deserialize<MkddPerformance>()
                ?? throw new InvalidOperationException(
                    $"Performance invalide dans {file}.");

            var key = (
                performance.SitePlayerId,
                courseName,
                timeType,
                performance.Frequency);

            if (!uniqueKeys.Add(key))
                throw new InvalidOperationException(
                    $"Doublon détecté : {key}");

            performances.Add(performance);
        }

        if (performances.Count !=
            root.GetProperty("PerformanceCount").GetInt32())
        {
            throw new InvalidOperationException(
                $"Nombre de performances incohérent : {file}");
        }

        imports.Add((courseName, timeType, performances));
    }

    Console.WriteLine(
        $"Performances validées : {uniqueKeys.Count}");

    // Sauvegarde avant migration et import.
    var backupService = new MkddDatabaseBackupService();

    string backupPath =
        await backupService.CreateBackupAsync(databasePath);

    Console.WriteLine($"Sauvegarde créée : {backupPath}");

    var options = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite($"Data Source={databasePath}")
        .Options;

    await using var db = new MkddDbContext(options);

    // Appliquer les migrations, dont AddLeaderboardPerformances.
    await db.Database.MigrateAsync();

    await using var transaction =
        await db.Database.BeginTransactionAsync();

    try
    {
        var players = await db.Players.ToDictionaryAsync(
            p => p.SitePlayerId);

        var courses = await db.Courses.ToDictionaryAsync(
            c => c.Name,
            StringComparer.OrdinalIgnoreCase);

        int newPlayers = 0;
        int inserted = 0;
        int updated = 0;

        // Créer les joueurs manquants.
        foreach (MkddPerformance performance in
            imports.SelectMany(i => i.Performances))
        {
            if (players.ContainsKey(performance.SitePlayerId))
                continue;

            var player = new MkddPlayer
            {
                SitePlayerId = performance.SitePlayerId,
                Name = performance.PlayerName,
                Country = performance.Country
            };

            db.Players.Add(player);
            players.Add(performance.SitePlayerId, player);
            newPlayers++;
        }

        await db.SaveChangesAsync();

        // Charger les performances déjà enregistrées.
        var existing = await db.LeaderboardPerformances
            .ToListAsync();

        var existingByKey = existing.ToDictionary(
            p => (
                p.PlayerId,
                p.CourseId,
                p.TimeType,
                p.Frequency));

        DateTimeOffset importedAt = DateTimeOffset.UtcNow;

        foreach (var import in imports)
        {
            if (!courses.TryGetValue(
                import.CourseName,
                out MkddCourse? course))
            {
                throw new InvalidOperationException(
                    $"Circuit introuvable : {import.CourseName}");
            }

            foreach (MkddPerformance source in import.Performances)
            {
                MkddPlayer player = players[source.SitePlayerId];

                var key = (
                    player.Id,
                    course.Id,
                    import.TimeType,
                    source.Frequency);

                if (existingByKey.TryGetValue(
                    key,
                    out MkddLeaderboardPerformance? target))
                {
                    target.Rank = source.Rank;
                    target.Time = source.Time;
                    target.Standard = source.Standard;
                    target.RecordDate = source.RecordDate;
                    target.VideoUrl = source.VideoUrl;
                    target.ImportedAt = importedAt;

                    updated++;
                }
                else
                {
                    target = new MkddLeaderboardPerformance
                    {
                        PlayerId = player.Id,
                        CourseId = course.Id,
                        TimeType = import.TimeType,
                        Frequency = source.Frequency,
                        Rank = source.Rank,
                        Time = source.Time,
                        Standard = source.Standard,
                        RecordDate = source.RecordDate,
                        VideoUrl = source.VideoUrl,
                        ImportedAt = importedAt
                    };

                    db.LeaderboardPerformances.Add(target);
                    existingByKey.Add(key, target);

                    inserted++;
                }
            }
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        Console.WriteLine();
        Console.WriteLine("=== IMPORT TERMINÉ ===");
        Console.WriteLine($"Nouveaux joueurs : {newPlayers}");
        Console.WriteLine($"Performances insérées : {inserted}");
        Console.WriteLine($"Performances mises à jour : {updated}");
        Console.WriteLine($"Sauvegarde : {backupPath}");
    }
    catch
    {
        await transaction.RollbackAsync();
        throw;
    }
}

static async Task DryRunLeaderboardsAsync(string[] arguments)
{
    Console.WriteLine("=== DRY-RUN CLASSEMENTS MKDD ===");

    string databasePath = ResolveDatabasePath(arguments);

    string jsonDirectory = Path.Combine(
        Directory.GetCurrentDirectory(),
        "imports",
        "leaderboards");

    if (!File.Exists(databasePath))
    {
        Console.WriteLine($"Base introuvable : {databasePath}");
        return;
    }

    if (!Directory.Exists(jsonDirectory))
    {
        Console.WriteLine($"Dossier introuvable : {jsonDirectory}");
        return;
    }

    string[] files = Directory.GetFiles(
        jsonDirectory,
        "*.json");

    if (files.Length != 32)
    {
        Console.WriteLine(
            $"Attention : {files.Length} fichiers trouvés au lieu de 32.");
        return;
    }

    var options = new DbContextOptionsBuilder<MkddDbContext>()
        .UseSqlite(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
            }.ToString())
        .Options;

    await using var db = new MkddDbContext(options);

    HashSet<int> existingPlayerIds =
        (await db.Players
            .AsNoTracking()
            .Select(player => player.SitePlayerId)
            .ToListAsync())
        .ToHashSet();

    HashSet<string> existingCourseNames =
        (await db.Courses
            .AsNoTracking()
            .Select(course => course.Name)
            .ToListAsync())
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    var jsonPlayerIds = new HashSet<int>();
    var jsonCourseNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    int totalPerformances = 0;

    foreach (string file in files)
    {
        using JsonDocument document =
            JsonDocument.Parse(
                await File.ReadAllTextAsync(file));

        JsonElement root = document.RootElement;

        string courseName =
            root.GetProperty("CourseName").GetString()!;

        jsonCourseNames.Add(courseName);

        JsonElement performances =
            root.GetProperty("Performances");

        totalPerformances += performances.GetArrayLength();

        foreach (JsonElement performance in
            performances.EnumerateArray())
        {
            int sitePlayerId =
                performance
                    .GetProperty("SitePlayerId")
                    .GetInt32();

            jsonPlayerIds.Add(sitePlayerId);
        }
    }

    int existingPlayers =
        jsonPlayerIds.Count(existingPlayerIds.Contains);

    int newPlayers =
        jsonPlayerIds.Count - existingPlayers;

    int existingCourses =
        jsonCourseNames.Count(existingCourseNames.Contains);

    int newCourses =
        jsonCourseNames.Count - existingCourses;

    Console.WriteLine();
    Console.WriteLine($"Base : {databasePath}");
    Console.WriteLine($"Fichiers JSON : {files.Length}");
    Console.WriteLine($"Performances JSON : {totalPerformances}");
    Console.WriteLine($"Joueurs uniques : {jsonPlayerIds.Count}");
    Console.WriteLine($"Joueurs existants : {existingPlayers}");
    Console.WriteLine($"Nouveaux joueurs : {newPlayers}");
    Console.WriteLine($"Circuits existants : {existingCourses}");
    Console.WriteLine($"Nouveaux circuits : {newCourses}");

    Console.WriteLine();
    Console.WriteLine("Aucune modification effectuée.");
}

static async Task DownloadAllLeaderboardsAsync()
{
    Console.WriteLine(
        "=== TÉLÉCHARGEMENT COMPLET DES CLASSEMENTS MKDD ===");

    string[] courses =
    [
        "Luigi Circuit",
        "Peach Beach",
        "Baby Park",
        "Dry Dry Desert",
        "Mushroom Bridge",
        "Mario Circuit",
        "Daisy Cruiser",
        "Waluigi Stadium",
        "Sherbet Land",
        "Mushroom City",
        "Yoshi Circuit",
        "DK Mountain",
        "Wario Colosseum",
        "Dino Dino Jungle",
        "Bowser's Castle",
        "Rainbow Road"
    ];

    // Dossier imports/leaderboards à la racine du projet.
    string outputDirectory = Path.Combine(
        Directory.GetCurrentDirectory(),
        "imports",
        "leaderboards");

    Directory.CreateDirectory(outputDirectory);

    Console.WriteLine(
        $"Dossier de sauvegarde : {outputDirectory}");

    using var httpClient = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
        "MKDDTracker/1.0");

    var downloader =
        new MkddLeaderboardDownloader(httpClient);

    var jsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true
    };

    int totalPerformances = 0;
    int successfulRankings = 0;

    for (int courseIndex = 0;
         courseIndex < courses.Length;
         courseIndex++)
    {
        for (int typeIndex = 0;
             typeIndex < 2;
             typeIndex++)
        {
            int courseId = courseIndex * 2 + typeIndex;

            string timeType =
                typeIndex == 0
                    ? "ThreeLap"
                    : "Flap";

            string courseName = courses[courseIndex];

            Console.WriteLine();
            Console.WriteLine(
                $"=== {courseName} / {timeType} ===");

            try
            {
                IReadOnlyList<MkddPerformance> performances =
                    await downloader.DownloadAsync(courseId);

                if (performances.Count == 0)
                {
                    Console.WriteLine(
                        "ATTENTION : classement vide, aucun fichier créé.");
                    continue;
                }

                string fileName =
                    $"{courseId:D2}-{timeType.ToLowerInvariant()}.json";

                string filePath =
                    Path.Combine(outputDirectory, fileName);

                var export = new
                {
                    CourseId = courseId,
                    CourseName = courseName,
                    TimeType = timeType,
                    SourceUrl =
                        $"https://www.mariokart64.com/mkdd/coursec.php?cid={courseId}",
                    DownloadedAt = DateTimeOffset.UtcNow,
                    PerformanceCount = performances.Count,
                    Performances = performances
                };

                string json =
                    JsonSerializer.Serialize(export, jsonOptions);

                await File.WriteAllTextAsync(
                    filePath,
                    json);

                Console.WriteLine(
                    $"Fichier créé : {fileName}");

                Console.WriteLine(
                    $"Performances : {performances.Count}");

                Console.WriteLine(
                    $"Premier rang : {performances.Min(p => p.Rank)}");

                Console.WriteLine(
                    $"Dernier rang : {performances.Max(p => p.Rank)}");

                totalPerformances += performances.Count;
                successfulRankings++;
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"ERREUR : {ex.Message}");
            }

            await Task.Delay(
                TimeSpan.FromSeconds(2));
        }
    }

    Console.WriteLine();
    Console.WriteLine("=== BILAN FINAL ===");

    Console.WriteLine(
        $"Classements sauvegardés : {successfulRankings}/32");

    Console.WriteLine(
        $"Performances sauvegardées : {totalPerformances}");

    Console.WriteLine(
        $"Dossier : {outputDirectory}");

    Console.WriteLine(
        "La base de données n'a pas été modifiée.");
}

static async Task DownloadLeaderboardAsync(string[] arguments)
{
    Console.WriteLine(
        "=== TÉLÉCHARGEMENT CLASSEMENT MKDD ===");

    int courseId = 0;

    int argumentIndex = Array.FindIndex(
        arguments,
        argument => string.Equals(
            argument,
            "--download-leaderboard",
            StringComparison.OrdinalIgnoreCase));

    if (argumentIndex >= 0 &&
        argumentIndex + 1 < arguments.Length &&
        int.TryParse(
            arguments[argumentIndex + 1],
            out int parsedCourseId))
    {
        courseId = parsedCourseId;
    }

    Console.WriteLine($"CourseId : {courseId}");
    Console.WriteLine();

    using var httpClient = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
        "MKDDTracker/1.0");

    var downloader =
        new MkddLeaderboardDownloader(httpClient);

    IReadOnlyList<MkddPerformance> performances =
        await downloader.DownloadAsync(courseId);

    Console.WriteLine();
    Console.WriteLine("=== RÉSULTATS ===");

    Console.WriteLine(
        $"Performances récupérées : {performances.Count}");

    if (performances.Count == 0)
    {
        Console.WriteLine("Aucune performance récupérée.");
        return;
    }

    Console.WriteLine(
        $"Premier rang : {performances.Min(p => p.Rank)}");

    Console.WriteLine(
        $"Dernier rang : {performances.Max(p => p.Rank)}");

    int tiedRanks =
        performances
            .GroupBy(p => p.Rank)
            .Count(group => group.Count() > 1);

    Console.WriteLine(
        $"Rangs ex æquo : {tiedRanks}");

    Console.WriteLine();
    Console.WriteLine(
        "Exemple des 5 premières performances :");

    foreach (MkddPerformance performance in
        performances.Take(5))
    {
        Console.WriteLine(
            $"#{performance.Rank} | " +
            $"{performance.PlayerName} | " +
            $"{performance.Time} | " +
            $"{performance.RecordDate}");
    }

    Console.WriteLine();
    Console.WriteLine(
        "Aucune donnée enregistrée en base.");
}

static async Task AnalyzeHistoricalImportAsync(string[] arguments)
{
    Console.WriteLine(
        "=== ANALYSE IMPORT HISTORIQUE YAHOO ===");

    Console.WriteLine();

    string projectDirectory =
        Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                ".."));

    string importDirectory =
        Path.Combine(
            projectDirectory,
            "imports");

    string importFile =
        Path.Combine(
            importDirectory,
            "mkddtracker-import-approved.json");

    string outputDirectory =
        Path.Combine(
            importDirectory,
            "analysis");

    if (!File.Exists(importFile))
    {
        Console.WriteLine(
            $"Fichier introuvable : {importFile}");

        return;
    }

    Directory.CreateDirectory(
        outputDirectory);

    //
    // IMPORTANT :
    // ici nous utiliserons ensuite exactement
    // la même configuration que MkddDbContextFactory.
    //

    string databasePath = ResolveDatabasePath(arguments);

    Console.WriteLine(
        $"Import : {importFile}");

    Console.WriteLine(
        $"Base   : {databasePath}");

    Console.WriteLine();

    var dbOptions =
        new DbContextOptionsBuilder<MkddDbContext>()
            .UseSqlite(
                $"Data Source={databasePath}")
            .Options;

    await using var db =
        new MkddDbContext(
            dbOptions);

    var analyzer =
        new MkddHistoricalImportAnalyzer(
            db);

    HistoricalImportAnalysisResult result =
        await analyzer.AnalyzeAsync(
            importFile);

    var jsonOptions =
        new JsonSerializerOptions
        {
            WriteIndented = true,

            Encoder =
                JavaScriptEncoder
                    .UnsafeRelaxedJsonEscaping
        };

    WriteJson(
        Path.Combine(
            outputDirectory,
            "historical-import-analysis.json"),
        result,
        jsonOptions);

    WriteJson(
        Path.Combine(
            outputDirectory,
            "historical-player-matches.json"),
        result.Players,
        jsonOptions);

    WriteJson(
        Path.Combine(
            outputDirectory,
            "historical-course-matches.json"),
        result.Courses,
        jsonOptions);

    WriteJson(
        Path.Combine(
            outputDirectory,
            "historical-blocked-records.json"),
        result.BlockedRecords,
        jsonOptions);

    Console.WriteLine(
        "=== RÉSULTAT ===");

    Console.WriteLine();

    Console.WriteLine(
        $"Entrées JSON           : " +
        $"{result.InputRecordsCount:N0}");

    Console.WriteLine(
        $"Entrées mappables      : " +
        $"{result.MappableRecordsCount:N0}");

    Console.WriteLine(
        $"Entrées bloquées       : " +
        $"{result.BlockedRecordsCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Joueurs Yahoo uniques  : " +
        $"{result.UniqueExternalPlayersCount:N0}");

    Console.WriteLine(
        $"Joueurs correspondants : " +
        $"{result.MatchedPlayersCount:N0}");

    Console.WriteLine(
        $"Joueurs non trouvés    : " +
        $"{result.UnmatchedPlayersCount:N0}");

    Console.WriteLine(
        $"Joueurs ambigus        : " +
        $"{result.AmbiguousPlayersCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Circuits déjà présents          : " +
        $"{result.MatchedCoursesCount:N0}");

    Console.WriteLine(
        $"Circuits à créer                : " +
        $"{result.CreatableCoursesCount:N0}");

    Console.WriteLine(
        $"Codes circuits non pris en charge : " +
        $"{result.UnsupportedCoursesCount:N0}");

    Console.WriteLine(
        $"Entrées avec circuit à créer    : " +
        $"{result.RecordsUsingCreatableCoursesCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Rapports : {outputDirectory}");
}

static void WriteJson<T>(
    string filePath,
    T value,
    JsonSerializerOptions options)
{
    string json =
        JsonSerializer.Serialize(
            value,
            options);

    File.WriteAllText(
        filePath,
        json);
}

static async Task ImportHistoricalAsync(string[] arguments)
{
    Console.WriteLine(
        "=== IMPORT HISTORIQUE YAHOO ===");

    Console.WriteLine();

    string projectDirectory =
        Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                ".."));

    string importFile =
        Path.Combine(
            projectDirectory,
            "imports",
            "mkddtracker-import-approved.json");

    if (!File.Exists(importFile))
    {
        Console.WriteLine(
            $"Fichier introuvable : {importFile}");

        return;
    }

    string databasePath =
        ResolveDatabasePath(arguments);

    if (!File.Exists(databasePath))
    {
        Console.WriteLine(
            $"Base introuvable : {databasePath}");

        return;
    }

    Console.WriteLine(
        $"Import : {importFile}");

    Console.WriteLine(
        $"Base   : {databasePath}");

    Console.WriteLine();

    Console.WriteLine(
        $"Cette commande écrit dans la base suivante : {databasePath}");

    Console.WriteLine(
        "L'opération est exécutée dans une transaction.");

    Console.WriteLine(
        "Tape IMPORTER pour continuer :");

    string? confirmation =
        Console.ReadLine();

    if (!string.Equals(
            confirmation,
            "IMPORTER",
            StringComparison.Ordinal))
    {
        Console.WriteLine(
            "Import annulé.");

        return;
    }

    var dbOptions =
        new DbContextOptionsBuilder<MkddDbContext>()
            .UseSqlite(
                $"Data Source={databasePath}")
            .Options;

    await using var db =
        new MkddDbContext(
            dbOptions);

    var service =
        new MkddHistoricalImportService(
            db);

    HistoricalImportExecutionResult result =
        await service.ImportAsync(
            importFile);

    Console.WriteLine();
    Console.WriteLine("=== RÉSULTAT ===");
    Console.WriteLine();

    Console.WriteLine(
        $"Entrées JSON              : " +
        $"{result.InputRecordsCount:N0}");

    Console.WriteLine(
        $"Enregistrements invalides : " +
        $"{result.InvalidRecordsCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Circuits créés            : " +
        $"{result.CoursesCreatedCount:N0}");

    Console.WriteLine(
        $"Alias créés               : " +
        $"{result.AliasesCreatedCount:N0}");

    Console.WriteLine(
        $"Alias avec joueur moderne : " +
        $"{result.AliasesMatchedToPlayersCount:N0}");

    Console.WriteLine(
        $"Alias sans joueur moderne : " +
        $"{result.AliasesWithoutPlayerCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Performances existantes   : " +
        $"{result.PerformancesExistingCount:N0}");

    Console.WriteLine(
        $"Performances créées       : " +
        $"{result.PerformancesCreatedCount:N0}");

    Console.WriteLine(
        $"Sources créées            : " +
        $"{result.SourcesCreatedCount:N0}");

    Console.WriteLine();

    Console.WriteLine(
        $"Transaction validée       : " +
        $"{result.TransactionCommitted}");

    if (result.Errors.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("Erreurs");

        foreach (string error
                 in result.Errors)
        {
            Console.WriteLine(
                $"  - {error}");
        }
    }


}