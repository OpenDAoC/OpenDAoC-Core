using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MySqlConnector;
using static BinaryUtil;
using static TdlCrfConstants;
using static ToolDefaults;

Options options;
try
{
    options = Options.Parse(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Options.PrintUsage();
    return 1;
}

if (options.ShowHelp)
{
    Options.PrintUsage();
    return 0;
}

try
{
    MpakArchive archive = MpakArchive.Read(options.TemplatePath);
    MpakFile? tdlFile = archive.Files.FirstOrDefault(file => file.Name.Equals("tdl.crf", StringComparison.OrdinalIgnoreCase));
    if (tdlFile is null)
    {
        Console.Error.WriteLine($"{options.TemplatePath} does not contain tdl.crf");
        return 1;
    }

    Dictionary<int, Recipe> recipes = await FetchRecipesAsync(options.EnvFilePath);
    RebuildResult result = TdlCrfRebuilder.Rebuild(tdlFile.Data, recipes);

    Console.WriteLine("Rebuild summary");
    foreach ((string key, int value) in result.Stats)
    {
        Console.WriteLine($"  {key}: {value}");
    }

    if (result.Warnings.Count > 0)
    {
        Console.WriteLine($"  warnings: {result.Warnings.Count}");
        foreach (string warning in result.Warnings.Take(20))
        {
            Console.WriteLine($"    {warning}");
        }

        if (result.Warnings.Count > 20)
        {
            Console.WriteLine($"    ... {result.Warnings.Count - 20} more");
        }
    }

    if (options.DryRun)
    {
        return 0;
    }

    tdlFile.Data = result.Data;
    archive.Write(options.OutputPath);
    Console.WriteLine($"Wrote {options.OutputPath}");

    if (options.DumpCrfPath is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.DumpCrfPath))!);
        File.WriteAllBytes(options.DumpCrfPath, result.Data);
        Console.WriteLine($"Wrote {options.DumpCrfPath}");
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static async Task<Dictionary<int, Recipe>> FetchRecipesAsync(string envFilePath)
{
    LoadEnvFile(envFilePath);
    string connectionString = BuildConnectionString();

    var grouped = new Dictionary<int, MutableRecipe>();
    await using var connection = new MySqlConnection(connectionString);
    await connection.OpenAsync();

    await using (var readOnlyCommand = new MySqlCommand("SET SESSION TRANSACTION READ ONLY", connection))
    {
        await readOnlyCommand.ExecuteNonQueryAsync();
    }

    const string sql = """
        SELECT
            ci.CraftedItemID,
            ci.Id_nb,
            ci.CraftingLevel,
            ci.CraftingSkillType,
            product.Name AS ProductName,
            cx.IngredientId_nb,
            cx.Count AS IngredientCount,
            ingredient.Name AS IngredientName
        FROM CraftedItem ci
        LEFT JOIN itemtemplate product
            ON product.Id_nb = ci.Id_nb
        LEFT JOIN CraftedXItem cx
            ON cx.CraftedItemId_nb = ci.Id_nb
        LEFT JOIN itemtemplate ingredient
            ON ingredient.Id_nb = cx.IngredientId_nb
        WHERE ci.CraftedItemID REGEXP '^[0-9]+$'
        ORDER BY CAST(ci.CraftedItemID AS UNSIGNED), cx.CraftedXItem_ID
        """;

    await using var command = new MySqlCommand(sql, connection);
    await using MySqlDataReader reader = await command.ExecuteReaderAsync();

    while (await reader.ReadAsync())
    {
        int recipeId = int.Parse(reader.GetString("CraftedItemID"));
        if (!grouped.TryGetValue(recipeId, out MutableRecipe? recipe))
        {
            string idNb = ReadString(reader, "Id_nb");
            string productName = ReadString(reader, "ProductName");
            recipe = new MutableRecipe(
                recipeId,
                idNb,
                string.IsNullOrWhiteSpace(productName) ? idNb : productName,
                ReadInt(reader, "CraftingLevel"),
                ReadInt(reader, "CraftingSkillType"));
            grouped.Add(recipeId, recipe);
        }

        string ingredientId = ReadString(reader, "IngredientId_nb");
        if (!string.IsNullOrWhiteSpace(ingredientId))
        {
            string ingredientName = ReadString(reader, "IngredientName");
            recipe.Ingredients.Add(new Ingredient(
                ingredientId,
                string.IsNullOrWhiteSpace(ingredientName) ? ingredientId : ingredientName,
                ReadInt(reader, "IngredientCount")));
        }
    }

    return grouped.ToDictionary(
        pair => pair.Key,
        pair => new Recipe(
            pair.Value.RecipeId,
            pair.Value.IdNb,
            pair.Value.Name,
            pair.Value.Level,
            pair.Value.SkillType,
            pair.Value.Ingredients.ToArray()));
}

static string ReadString(MySqlDataReader reader, string name)
{
    int ordinal = reader.GetOrdinal(name);
    return reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);
}

static int ReadInt(MySqlDataReader reader, string name)
{
    int ordinal = reader.GetOrdinal(name);
    return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader.GetValue(ordinal));
}

static void LoadEnvFile(string path)
{
    if (!File.Exists(path))
    {
        return;
    }

    foreach (string rawLine in File.ReadLines(path))
    {
        string line = rawLine.Trim();
        if (line.Length == 0 || line.StartsWith('#') || !line.Contains('='))
        {
            continue;
        }

        string[] parts = line.Split('=', 2);
        string key = parts[0].Trim();
        string value = parts[1].Trim().Trim('"', '\'');
        if (Environment.GetEnvironmentVariable(key) is null)
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }
}

static string BuildConnectionString()
{
    string[] required =
    [
        "BLACKTHORN_PROD_DB_HOST",
        "BLACKTHORN_PROD_DB_NAME",
        "BLACKTHORN_PROD_DB_USER",
        "BLACKTHORN_PROD_DB_PASSWORD",
    ];
    string[] missing = required.Where(key => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(key))).ToArray();
    if (missing.Length > 0)
    {
        throw new InvalidOperationException($"Missing DB settings: {string.Join(", ", missing)}.");
    }

    var builder = new MySqlConnectionStringBuilder
    {
        Server = Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_HOST"),
        Port = uint.Parse(Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_PORT") ?? "3306"),
        Database = Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_NAME"),
        UserID = Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_USER"),
        Password = Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_PASSWORD"),
        CharacterSet = "utf8mb4",
        ConnectionTimeout = uint.Parse(Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_CONNECT_TIMEOUT") ?? "10"),
    };

    string? sslCa = Environment.GetEnvironmentVariable("BLACKTHORN_PROD_DB_SSL_CA");
    if (!string.IsNullOrWhiteSpace(sslCa))
    {
        builder.SslCa = sslCa;
    }

    return builder.ConnectionString;
}

sealed record Options(
    string TemplatePath,
    string OutputPath,
    string EnvFilePath,
    string? DumpCrfPath,
    bool DryRun,
    bool ShowHelp)
{
    public static Options Parse(string[] args)
    {
        string templatePath = DefaultTemplate;
        string outputPath = DefaultOutput;
        string envFilePath = DefaultEnvFile;
        string? dumpCrfPath = null;
        bool dryRun = false;
        bool showHelp = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;
                case "--template":
                    templatePath = ReadValue(args, ref i, arg);
                    break;
                case "--out":
                    outputPath = ReadValue(args, ref i, arg);
                    break;
                case "--env-file":
                    envFilePath = ReadValue(args, ref i, arg);
                    break;
                case "--dump-crf":
                    dumpCrfPath = ReadValue(args, ref i, arg);
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument: {arg}");
            }
        }

        return new Options(templatePath, outputPath, envFilePath, dumpCrfPath, dryRun, showHelp);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("Usage: dotnet run --project tools/rebuild-ifd-crafting -- [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --template <path>  Source ifd.mpk template");
        Console.WriteLine("  --out <path>       Output ifd.mpk");
        Console.WriteLine("  --env-file <path>  DB .env file");
        Console.WriteLine("  --dump-crf <path>  Also write rebuilt tdl.crf");
        Console.WriteLine("  --dry-run          Query and rebuild in memory without writing");
        Console.WriteLine("  -h, --help         Show this help");
    }

    private static string ReadValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"{option} requires a value");
        }

        index++;
        return args[index];
    }
}

sealed record Ingredient(string IdNb, string Name, int Count);

sealed record Recipe(int RecipeId, string IdNb, string Name, int Level, int SkillType, Ingredient[] Ingredients);

sealed record MutableRecipe(int RecipeId, string IdNb, string Name, int Level, int SkillType)
{
    public List<Ingredient> Ingredients { get; } = [];
}

sealed class MpakFile
{
    public MpakFile(string name, byte[] data, byte[] directoryEntry)
    {
        Name = name;
        Data = data;
        DirectoryEntry = directoryEntry;
    }

    public string Name { get; }
    public byte[] Data { get; set; }
    public byte[] DirectoryEntry { get; }
}

sealed class MpakArchive
{
    private MpakArchive(byte version, uint archiveMagic, byte[] nameBlock, List<MpakFile> files)
    {
        Version = version;
        ArchiveMagic = archiveMagic;
        NameBlock = nameBlock;
        Files = files;
    }

    private byte Version { get; }
    private uint ArchiveMagic { get; }
    private byte[] NameBlock { get; }
    public List<MpakFile> Files { get; }

    public static MpakArchive Read(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length < 21 || Encoding.ASCII.GetString(raw, 0, 4) != "MPAK")
        {
            throw new InvalidOperationException($"{path} is not an MPAK archive");
        }

        byte version = raw[4];
        byte[] header = raw[5..21];
        for (int i = 0; i < header.Length; i++)
        {
            header[i] ^= (byte)i;
        }

        uint archiveMagic = ReadUInt32(header, 0);
        int directorySize = checked((int)ReadUInt32(header, 4));
        int nameSize = checked((int)ReadUInt32(header, 8));
        int fileCount = checked((int)ReadUInt32(header, 12));

        int offset = 21;
        byte[] nameBlock = raw[offset..(offset + nameSize)];
        offset += nameSize;
        byte[] directory = ZlibDecompress(raw.AsSpan(offset, directorySize));
        offset += directorySize;

        var files = new List<MpakFile>(fileCount);
        int fileOffset = offset;
        for (int i = 0; i < fileCount; i++)
        {
            byte[] entry = directory.AsSpan(i * 0x11C, 0x11C).ToArray();
            int nameLength = Array.IndexOf(entry, (byte)0, 0, 256);
            if (nameLength < 0)
            {
                nameLength = 256;
            }

            string name = Encoding.UTF8.GetString(entry, 0, nameLength);
            int compressedSize = checked((int)ReadUInt32(entry, 276));
            byte[] data = ZlibDecompress(raw.AsSpan(fileOffset, compressedSize));
            fileOffset += compressedSize;
            files.Add(new MpakFile(name, data, entry));
        }

        return new MpakArchive(version, archiveMagic, nameBlock, files);
    }

    public void Write(string path)
    {
        var directory = new List<byte>();
        var compressedFiles = new List<byte[]>(Files.Count);

        foreach (MpakFile file in Files)
        {
            byte[] compressed = ZlibCompress(file.Data);
            compressedFiles.Add(compressed);

            byte[] entry = file.DirectoryEntry.ToArray();
            Array.Clear(entry, 0, 256);
            byte[] encodedName = Encoding.UTF8.GetBytes(file.Name);
            if (encodedName.Length >= 256)
            {
                throw new InvalidOperationException($"MPAK filename is too long: {file.Name}");
            }

            encodedName.CopyTo(entry, 0);
            WriteUInt32(entry, 268, file.Data.Length);
            WriteUInt32(entry, 276, compressed.Length);
            directory.AddRange(entry);
        }

        byte[] compressedDirectory = ZlibCompress(directory.ToArray());
        byte[] header = new byte[16];
        WriteUInt32(header, 0, checked((int)ArchiveMagic));
        WriteUInt32(header, 4, compressedDirectory.Length);
        WriteUInt32(header, 8, NameBlock.Length);
        WriteUInt32(header, 12, Files.Count);
        for (int i = 0; i < header.Length; i++)
        {
            header[i] ^= (byte)i;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var output = File.Create(path);
        output.Write(Encoding.ASCII.GetBytes("MPAK"));
        output.WriteByte(Version);
        output.Write(header);
        output.Write(NameBlock);
        output.Write(compressedDirectory);
        foreach (byte[] compressed in compressedFiles)
        {
            output.Write(compressed);
        }
    }
}

sealed record RebuildResult(byte[] Data, Dictionary<string, int> Stats, List<string> Warnings);

static class ToolDefaults
{
    public const string DefaultTemplate = @"C:\Users\joshg\Downloads\daocblackthorn (1)\data\ifd.mpk";
    public const string DefaultOutput = @"GameServer\blackthorn\client\data\ifd.mpk";

    public static string DefaultEnvFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".codex",
        "secrets",
        "blackthorn-prod-db.env");
}

static class TdlCrfConstants
{
    public const int RecipeRecordSize = 88;
    public const int StringBaseOffset = 76;
    public const int StringIndexOffset = 96046;
    public const int StringCount = 2699;
}

static class BinaryUtil
{
    public static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, sizeof(ushort)));
    }

    public static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, sizeof(uint)));
    }

    public static void WriteUInt16(Span<byte> data, int offset, int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data.Slice(offset, sizeof(ushort)), checked((ushort)value));
    }

    public static void WriteUInt32(Span<byte> data, int offset, int value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(offset, sizeof(uint)), checked((uint)value));
    }

    public static byte[] ZlibDecompress(ReadOnlySpan<byte> data)
    {
        using var input = new MemoryStream(data.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    public static byte[] ZlibCompress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data, 0, data.Length);
        }

        return output.ToArray();
    }
}

static class TdlCrfRebuilder
{
    private static readonly string[] MaterialSuffixes =
    [
        "metal bars",
        "leather squares",
        "leather square",
        "heavy thread",
        "wooden boards",
    ];

    public static RebuildResult Rebuild(byte[] templateCrf, IReadOnlyDictionary<int, Recipe> recipes)
    {
        byte[] crf = templateCrf.ToArray();
        Dictionary<string, int> stringIds = ParseCrfStringIds(templateCrf);
        Dictionary<int, List<int>> offsetsByRecipeId = FindRecipeOffsets(templateCrf);
        var warnings = new List<string>();
        var stats = new Dictionary<string, int>
        {
            ["template_recipe_ids"] = offsetsByRecipeId.Count,
            ["db_recipe_ids"] = recipes.Count,
            ["updated_rows"] = 0,
            ["updated_recipe_ids"] = 0,
            ["missing_template_rows"] = 0,
            ["skipped_rows"] = 0,
        };

        foreach ((int recipeId, Recipe recipe) in recipes)
        {
            if (!offsetsByRecipeId.TryGetValue(recipeId, out List<int>? offsets))
            {
                stats["missing_template_rows"]++;
                continue;
            }

            int updatedThisRecipe = 0;
            foreach (int offset in offsets)
            {
                if (UpdateRecipeRecord(crf, offset, recipe, stringIds, warnings))
                {
                    stats["updated_rows"]++;
                    updatedThisRecipe++;
                }
                else
                {
                    stats["skipped_rows"]++;
                }
            }

            if (updatedThisRecipe > 0)
            {
                stats["updated_recipe_ids"]++;
            }
        }

        return new RebuildResult(crf, stats, warnings);
    }

    private static Dictionary<string, int> ParseCrfStringIds(byte[] crf)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < StringCount; index++)
        {
            int relative = checked((int)ReadUInt32(crf, StringIndexOffset + index * 4));
            int start = StringBaseOffset + relative;
            int end = Array.IndexOf(crf, (byte)0, start);
            string value = Encoding.Latin1.GetString(crf, start, end - start);
            string normalized = NormalizeName(value);
            ids.TryAdd(normalized, index + 1);
            ids.TryAdd(normalized.Replace(" ", "", StringComparison.Ordinal), index + 1);
        }

        return ids;
    }

    private static Dictionary<int, List<int>> FindRecipeOffsets(byte[] crf)
    {
        var offsetsById = new Dictionary<int, List<int>>();
        int offset = 0;
        while (offset <= crf.Length - RecipeRecordSize)
        {
            if (!PlausibleRecipeRecord(crf, offset))
            {
                offset += 2;
                continue;
            }

            int length = 1;
            uint previousId = ReadUInt32(crf, offset);
            int probe = offset + RecipeRecordSize;
            while (PlausibleRecipeRecord(crf, probe) && ReadUInt32(crf, probe) == previousId + 1)
            {
                length++;
                previousId++;
                probe += RecipeRecordSize;
            }

            if (length >= 5)
            {
                for (int rowOffset = offset; rowOffset < probe; rowOffset += RecipeRecordSize)
                {
                    int recipeId = checked((int)ReadUInt32(crf, rowOffset));
                    if (!offsetsById.TryGetValue(recipeId, out List<int>? offsets))
                    {
                        offsets = [];
                        offsetsById.Add(recipeId, offsets);
                    }

                    offsets.Add(rowOffset);
                }

                offset = probe;
            }
            else
            {
                offset += 2;
            }
        }

        return offsetsById;
    }

    private static bool PlausibleRecipeRecord(byte[] crf, int offset)
    {
        if (offset < 0 || offset + RecipeRecordSize > crf.Length)
        {
            return false;
        }

        uint recipeId = ReadUInt32(crf, offset);
        uint materialName = ReadUInt32(crf, offset + 4);
        ushort productName = ReadUInt16(crf, offset + 12);
        ushort level = ReadUInt16(crf, offset + 14);

        if (recipeId is < 1 or > 25000)
        {
            return false;
        }

        if (materialName is < 1 or > StringCount)
        {
            return false;
        }

        if (productName is < 1 or > StringCount)
        {
            return false;
        }

        if (level > 1400)
        {
            return false;
        }

        foreach (int ingredientOffset in new[] { 24, 32, 40, 48, 56, 64, 72, 80 })
        {
            uint ingredientName = ReadUInt32(crf, offset + ingredientOffset);
            ushort ingredientCount = ReadUInt16(crf, offset + ingredientOffset + 4);
            if (ingredientName == 0)
            {
                continue;
            }

            if (ingredientName is < 1 or > StringCount || ingredientCount > 5000)
            {
                return false;
            }
        }

        return true;
    }

    private static bool UpdateRecipeRecord(
        byte[] crf,
        int offset,
        Recipe recipe,
        IReadOnlyDictionary<string, int> stringIds,
        List<string> warnings)
    {
        byte[] original = crf.AsSpan(offset, RecipeRecordSize).ToArray();
        int productNameId = FindStringId(recipe.Name, stringIds) ?? ReadUInt16(original, 12);

        WriteUInt32(crf, offset, recipe.RecipeId);
        WriteUInt16(crf, offset + 12, productNameId);
        WriteUInt16(crf, offset + 14, recipe.Level);

        int[] ingredientSlots = [24, 32, 40, 48, 56, 64, 72, 80];
        bool encodedAnyIngredient = false;
        for (int slotIndex = 0; slotIndex < ingredientSlots.Length; slotIndex++)
        {
            int ingredientOffset = ingredientSlots[slotIndex];
            if (slotIndex >= recipe.Ingredients.Length)
            {
                WriteUInt32(crf, offset + ingredientOffset, 0);
                WriteUInt16(crf, offset + ingredientOffset + 4, 0);
                continue;
            }

            Ingredient ingredient = recipe.Ingredients[slotIndex];
            int? ingredientNameId = FindIngredientBaseId(ingredient, stringIds);
            if (ingredientNameId is null)
            {
                original.CopyTo(crf.AsSpan(offset, RecipeRecordSize));
                warnings.Add($"recipe {recipe.RecipeId}: cannot encode ingredient name '{ingredient.Name}'; left template row unchanged");
                return false;
            }

            WriteUInt32(crf, offset + ingredientOffset, ingredientNameId.Value);
            WriteUInt16(crf, offset + ingredientOffset + 4, ingredient.Count);
            encodedAnyIngredient = true;
        }

        return encodedAnyIngredient;
    }

    private static int? FindIngredientBaseId(Ingredient ingredient, IReadOnlyDictionary<string, int> stringIds)
    {
        string normalized = NormalizeName(ingredient.Name);
        foreach (string suffix in MaterialSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                int? found = FindStringId(suffix, stringIds);
                if (found is not null)
                {
                    return found.Value;
                }
            }
        }

        int? direct = FindStringId(normalized, stringIds);
        if (direct is not null)
        {
            return direct.Value;
        }

        string[] words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int size = Math.Min(5, words.Length); size > 0; size--)
        {
            string suffix = string.Join(' ', words[^size..]);
            int? found = FindStringId(suffix, stringIds);
            if (found is not null)
            {
                return found.Value;
            }
        }

        return null;
    }

    private static int? FindStringId(string name, IReadOnlyDictionary<string, int> stringIds)
    {
        string normalized = NormalizeName(name);
        if (stringIds.TryGetValue(normalized, out int value))
        {
            return value;
        }

        string compact = normalized.Replace(" ", "", StringComparison.Ordinal);
        if (stringIds.TryGetValue(compact, out value))
        {
            return value;
        }

        if (normalized.EndsWith('s'))
        {
            string singular = normalized[..^1];
            if (stringIds.TryGetValue(singular, out value))
            {
                return value;
            }

            string compactSingular = singular.Replace(" ", "", StringComparison.Ordinal);
            if (stringIds.TryGetValue(compactSingular, out value))
            {
                return value;
            }
        }
        else
        {
            string plural = normalized + "s";
            if (stringIds.TryGetValue(plural, out value))
            {
                return value;
            }

            string compactPlural = plural.Replace(" ", "", StringComparison.Ordinal);
            if (stringIds.TryGetValue(compactPlural, out value))
            {
                return value;
            }
        }

        return null;
    }

    private static string NormalizeName(string value)
    {
        string lowered = value.ToLowerInvariant().Replace("'", "", StringComparison.Ordinal);
        string cleaned = Regex.Replace(lowered, "[^a-z0-9]+", " ");
        return Regex.Replace(cleaned, "\\s+", " ").Trim();
    }
}
