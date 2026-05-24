using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using System.Globalization;

namespace Blackthorn.ZoneMapParchment;

internal static class Program
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg"
    };

    public static int Main(string[] args)
    {
        if (!CliOptions.TryParse(args, out CliOptions options, out string? error))
        {
            if (!string.IsNullOrWhiteSpace(error))
            {
                Console.Error.WriteLine(error);
                Console.Error.WriteLine();
            }

            Console.Error.WriteLine(CliOptions.Usage);
            return string.IsNullOrWhiteSpace(error) ? 0 : 1;
        }

        try
        {
            IReadOnlyList<FileInfo> inputs = ResolveInputs(options);
            if (inputs.Count == 0)
            {
                Console.Error.WriteLine("No supported input images were found.");
                return 1;
            }

            Directory.CreateDirectory(options.OutputDirectory.FullName);

            foreach (FileInfo input in inputs)
            {
                FileInfo output = ResolveOutput(input, options);
                if (output.Exists && !options.Overwrite)
                {
                    Console.WriteLine($"Skipping {input.FullName}; {output.FullName} already exists.");
                    continue;
                }

                Directory.CreateDirectory(output.DirectoryName!);
                Console.WriteLine($"Styling {input.FullName}");

                using Image<Rgba32> rawMap = Image.Load<Rgba32>(input.FullName);
                using Image<Rgba32> parchmentMap = ParchmentRenderer.Render(rawMap, options.Style);

                SaveImage(parchmentMap, output, options);
                Console.WriteLine($"  -> {output.FullName}");
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static IReadOnlyList<FileInfo> ResolveInputs(CliOptions options)
    {
        if (options.InputFile != null)
        {
            return new[] { options.InputFile };
        }

        SearchOption searchOption = options.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return options.InputDirectory!
            .EnumerateFiles("*.*", searchOption)
            .Where(file => SupportedExtensions.Contains(file.Extension))
            .OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static FileInfo ResolveOutput(FileInfo input, CliOptions options)
    {
        string extension = options.OutputFormat == OutputFormat.Jpeg ? ".jpg" : ".png";
        string fileName = $"{Path.GetFileNameWithoutExtension(input.Name)}{options.Suffix}{extension}";

        if (options.InputDirectory == null || !options.PreserveDirectories)
        {
            return new FileInfo(Path.Combine(options.OutputDirectory.FullName, fileName));
        }

        string relativeDirectory = Path.GetRelativePath(options.InputDirectory.FullName, input.DirectoryName!);
        return new FileInfo(Path.Combine(options.OutputDirectory.FullName, relativeDirectory, fileName));
    }

    private static void SaveImage(Image<Rgba32> image, FileInfo output, CliOptions options)
    {
        if (options.OutputFormat == OutputFormat.Jpeg)
        {
            image.SaveAsJpeg(output.FullName, new JpegEncoder { Quality = options.JpegQuality });
            return;
        }

        image.SaveAsPng(output.FullName, new PngEncoder());
    }
}

internal sealed class CliOptions
{
    public const string Usage = """
    Blackthorn Zone Map Parchment

    Converts raw DAoC-MapCreator zone exports into old parchment-style base maps.
    This tool does not add markers, labels, keeps, POIs, or live overlays.

    Required:
      --input <file-or-directory>
      --output <directory>

    Optional:
      --preset <classic|faded|ink>       Default: classic
      --strength <0.0-1.5>               Default: 1.0
      --suffix <text>                    Default: _parchment
      --format <png|jpg>                 Default: png
      --quality <1-100>                  JPEG only. Default: 95
      --recursive                        Include nested input directories
      --flat                             Do not preserve nested directory layout
      --overwrite                        Replace existing outputs
      --help

    Example:
      dotnet run --project tools/zone-map-parchment -- --input D:\daoc-maps\raw --output D:\daoc-maps\parchment --recursive --overwrite
    """;

    public FileInfo? InputFile { get; private init; }

    public DirectoryInfo? InputDirectory { get; private init; }

    public DirectoryInfo OutputDirectory { get; private init; } = null!;

    public string Suffix { get; private init; } = "_parchment";

    public OutputFormat OutputFormat { get; private init; } = OutputFormat.Png;

    public int JpegQuality { get; private init; } = 95;

    public bool Recursive { get; private init; }

    public bool PreserveDirectories { get; private init; } = true;

    public bool Overwrite { get; private init; }

    public ParchmentStyle Style { get; private init; } = ParchmentStyle.Classic(1.0);

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        options = new CliOptions();
        error = null;

        if (args.Length == 0 || args.Any(arg => arg is "--help" or "-h" or "/?"))
        {
            return false;
        }

        string? inputPath = null;
        string? outputPath = null;
        string suffix = "_parchment";
        string preset = "classic";
        double strength = 1.0;
        OutputFormat outputFormat = OutputFormat.Png;
        int quality = 95;
        bool recursive = false;
        bool preserveDirectories = true;
        bool overwrite = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--input":
                    inputPath = RequireValue(args, ref i, arg, out error);
                    if (error != null) return false;
                    break;
                case "--output":
                    outputPath = RequireValue(args, ref i, arg, out error);
                    if (error != null) return false;
                    break;
                case "--suffix":
                    suffix = RequireValue(args, ref i, arg, out error) ?? suffix;
                    if (error != null) return false;
                    break;
                case "--preset":
                    preset = RequireValue(args, ref i, arg, out error) ?? preset;
                    if (error != null) return false;
                    break;
                case "--strength":
                    string? strengthValue = RequireValue(args, ref i, arg, out error);
                    if (error != null) return false;
                    if (!double.TryParse(strengthValue, NumberStyles.Float, CultureInfo.InvariantCulture, out strength)
                        || strength < 0
                        || strength > 1.5)
                    {
                        error = "--strength must be a number from 0.0 to 1.5.";
                        return false;
                    }
                    break;
                case "--format":
                    string? formatValue = RequireValue(args, ref i, arg, out error);
                    if (error != null) return false;
                    if (!Enum.TryParse(formatValue, ignoreCase: true, out outputFormat))
                    {
                        error = "--format must be png or jpg.";
                        return false;
                    }
                    break;
                case "--quality":
                    string? qualityValue = RequireValue(args, ref i, arg, out error);
                    if (error != null) return false;
                    if (!int.TryParse(qualityValue, out quality) || quality < 1 || quality > 100)
                    {
                        error = "--quality must be a number from 1 to 100.";
                        return false;
                    }
                    break;
                case "--recursive":
                    recursive = true;
                    break;
                case "--flat":
                    preserveDirectories = false;
                    break;
                case "--overwrite":
                    overwrite = true;
                    break;
                default:
                    error = $"Unknown argument: {arg}";
                    return false;
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
        {
            error = "--input is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            error = "--output is required.";
            return false;
        }

        FileInfo? inputFile = null;
        DirectoryInfo? inputDirectory = null;

        if (File.Exists(inputPath))
        {
            inputFile = new FileInfo(inputPath);
            if (!ProgramSupportedExtension(inputFile))
            {
                error = $"Unsupported input extension: {inputFile.Extension}";
                return false;
            }
        }
        else if (Directory.Exists(inputPath))
        {
            inputDirectory = new DirectoryInfo(inputPath);
        }
        else
        {
            error = $"Input path does not exist: {inputPath}";
            return false;
        }

        ParchmentStyle style;
        try
        {
            style = ParchmentStyle.FromPreset(preset, strength);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }

        options = new CliOptions
        {
            InputFile = inputFile,
            InputDirectory = inputDirectory,
            OutputDirectory = new DirectoryInfo(outputPath),
            Suffix = suffix,
            OutputFormat = outputFormat,
            JpegQuality = quality,
            Recursive = recursive,
            PreserveDirectories = preserveDirectories,
            Overwrite = overwrite,
            Style = style
        };

        return true;
    }

    private static bool ProgramSupportedExtension(FileInfo file)
    {
        return file.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || file.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || file.Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    private static string? RequireValue(string[] args, ref int index, string option, out string? error)
    {
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            error = $"{option} requires a value.";
            return null;
        }

        error = null;
        index++;
        return args[index];
    }
}

internal enum OutputFormat
{
    Png,
    Jpg,
    Jpeg = Jpg
}

internal readonly record struct ParchmentStyle(
    Rgb LightPaper,
    Rgb MidPaper,
    Rgb DarkInk,
    Rgb Olive,
    Rgb Water,
    Rgb DeepWater,
    double Strength,
    double InkStrength,
    double WaterStrength,
    double GrainStrength,
    double EdgeAgeStrength)
{
    public static ParchmentStyle Classic(double strength)
    {
        return new ParchmentStyle(
            new Rgb(238, 214, 151),
            new Rgb(204, 168, 101),
            new Rgb(79, 49, 24),
            new Rgb(111, 112, 62),
            new Rgb(82, 116, 111),
            new Rgb(47, 76, 78),
            strength,
            0.72,
            0.76,
            0.58,
            0.72);
    }

    public static ParchmentStyle FromPreset(string preset, double strength)
    {
        ParchmentStyle style = preset.ToLowerInvariant() switch
        {
            "classic" => Classic(strength),
            "faded" => new ParchmentStyle(
                new Rgb(246, 225, 166),
                new Rgb(215, 185, 119),
                new Rgb(94, 63, 34),
                new Rgb(128, 126, 76),
                new Rgb(99, 130, 124),
                new Rgb(62, 89, 90),
                strength,
                0.52,
                0.60,
                0.45,
                0.54),
            "ink" => new ParchmentStyle(
                new Rgb(230, 199, 130),
                new Rgb(184, 140, 74),
                new Rgb(50, 31, 18),
                new Rgb(90, 94, 52),
                new Rgb(62, 96, 94),
                new Rgb(35, 57, 60),
                strength,
                0.96,
                0.88,
                0.72,
                0.92),
            _ => throw new ArgumentException($"Unknown preset: {preset}. Use classic, faded, or ink.")
        };

        return style;
    }
}

internal static class ParchmentRenderer
{
    public static Image<Rgba32> Render(Image<Rgba32> source, ParchmentStyle style)
    {
        int width = source.Width;
        int height = source.Height;
        Rgba32[] input = new Rgba32[width * height];
        Rgba32[] output = new Rgba32[input.Length];
        byte[] luminance = new byte[input.Length];
        byte[] waterMask = new byte[input.Length];

        source.CopyPixelDataTo(input);
        BuildMasks(input, luminance, waterMask);

        double strength = style.Strength;

        for (int y = 0; y < height; y++)
        {
            double normalizedY = height <= 1 ? 0.0 : y / (double)(height - 1);
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                Rgba32 pixel = input[index];

                if (pixel.A == 0)
                {
                    output[index] = pixel;
                    continue;
                }

                double luma = luminance[index] / 255.0;
                double water = waterMask[index] / 255.0;
                double vegetation = VegetationLikelihood(pixel);
                double saturation = Saturation(pixel);
                double normalizedX = width <= 1 ? 0.0 : x / (double)(width - 1);

                Rgb paperRamp = Rgb.Lerp(style.DarkInk, style.LightPaper, Math.Pow(luma, 0.68));
                Rgb oldTerrain = Rgb.Lerp(style.MidPaper, paperRamp, 0.67);
                oldTerrain = Rgb.Lerp(oldTerrain, style.Olive, vegetation * 0.34 * strength);

                Rgb originalCue = new(pixel.R, pixel.G, pixel.B);
                oldTerrain = Rgb.Lerp(oldTerrain, originalCue, Clamp01(saturation * 0.12));

                Rgb waterColor = Rgb.Lerp(style.DeepWater, style.Water, Math.Pow(luma, 0.58));
                Rgb color = Rgb.Lerp(oldTerrain, waterColor, water * style.WaterStrength * strength);

                double paperNoise = PaperNoise(x, y, width, height);
                double fiber = FiberNoise(x, y);
                double grain = (paperNoise * 0.17 + fiber * 0.05) * style.GrainStrength * strength;
                color = color.Adjust(1.0 + grain);

                double edge = Sobel(luminance, width, height, x, y);
                double shoreline = Shoreline(waterMask, width, height, x, y);
                double ink = Clamp01(edge * style.InkStrength * 1.8 + shoreline * 0.62);
                color = Rgb.Lerp(color, style.DarkInk, ink * strength);

                double edgeAge = EdgeAge(normalizedX, normalizedY);
                color = Rgb.Lerp(color, style.DarkInk, edgeAge * style.EdgeAgeStrength * 0.38 * strength);
                color = Rgb.Lerp(color, style.LightPaper, CenterWear(normalizedX, normalizedY) * 0.08 * strength);

                output[index] = new Rgba32(color.RByte, color.GByte, color.BByte, pixel.A);
            }
        }

        return Image.LoadPixelData<Rgba32>(output, width, height);
    }

    private static void BuildMasks(Rgba32[] input, byte[] luminance, byte[] waterMask)
    {
        for (int i = 0; i < input.Length; i++)
        {
            Rgba32 pixel = input[i];
            luminance[i] = (byte)Math.Round(pixel.R * 0.299 + pixel.G * 0.587 + pixel.B * 0.114);

            double blueDominance = (pixel.B - Math.Max(pixel.R, pixel.G)) / 95.0;
            double coolGreenWater = (pixel.B + pixel.G - pixel.R * 1.62) / 255.0;
            double notWhiteUi = 1.0 - Clamp01((luminance[i] - 224) / 31.0);
            double water = Clamp01(Math.Max(blueDominance, coolGreenWater * 0.72) * notWhiteUi);
            waterMask[i] = (byte)Math.Round(water * 255.0);
        }
    }

    private static double VegetationLikelihood(Rgba32 pixel)
    {
        double greenLead = (pixel.G - Math.Max(pixel.R, pixel.B) * 0.78) / 140.0;
        double notBright = 1.0 - Clamp01((Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - 218) / 37.0);
        return Clamp01(greenLead * notBright);
    }

    private static double Saturation(Rgba32 pixel)
    {
        double max = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
        double min = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
        return max <= 0 ? 0 : (max - min) / max;
    }

    private static double Sobel(byte[] luminance, int width, int height, int x, int y)
    {
        int left = Math.Max(0, x - 1);
        int right = Math.Min(width - 1, x + 1);
        int up = Math.Max(0, y - 1);
        int down = Math.Min(height - 1, y + 1);

        int ul = luminance[up * width + left];
        int u = luminance[up * width + x];
        int ur = luminance[up * width + right];
        int l = luminance[y * width + left];
        int r = luminance[y * width + right];
        int dl = luminance[down * width + left];
        int d = luminance[down * width + x];
        int dr = luminance[down * width + right];

        int gx = -ul - 2 * l - dl + ur + 2 * r + dr;
        int gy = -ul - 2 * u - ur + dl + 2 * d + dr;

        return Clamp01(Math.Sqrt(gx * gx + gy * gy) / 780.0);
    }

    private static double Shoreline(byte[] waterMask, int width, int height, int x, int y)
    {
        int left = Math.Max(0, x - 1);
        int right = Math.Min(width - 1, x + 1);
        int up = Math.Max(0, y - 1);
        int down = Math.Min(height - 1, y + 1);
        int center = waterMask[y * width + x];

        int contrast = Math.Abs(center - waterMask[y * width + left])
            + Math.Abs(center - waterMask[y * width + right])
            + Math.Abs(center - waterMask[up * width + x])
            + Math.Abs(center - waterMask[down * width + x]);

        return Clamp01(contrast / 360.0);
    }

    private static double PaperNoise(int x, int y, int width, int height)
    {
        double scale = Math.Max(width, height) / 2048.0;
        scale = Math.Max(0.5, scale);

        double low = ValueNoise(x / (94.0 * scale), y / (94.0 * scale), 11);
        double mid = ValueNoise(x / (31.0 * scale), y / (31.0 * scale), 37);
        double high = ValueNoise(x / (9.0 * scale), y / (9.0 * scale), 73);

        return (low * 0.56 + mid * 0.31 + high * 0.13) - 0.5;
    }

    private static double FiberNoise(int x, int y)
    {
        double waveringLine = Math.Sin((y + ValueNoise(x / 80.0, y / 24.0, 101) * 18.0) * 0.42);
        double thread = ValueNoise(x / 7.0, y / 120.0, 151) - 0.5;
        return waveringLine * 0.5 + thread;
    }

    private static double EdgeAge(double x, double y)
    {
        double nearestEdge = Math.Min(Math.Min(x, 1.0 - x), Math.Min(y, 1.0 - y));
        double charredEdge = 1.0 - Clamp01(nearestEdge / 0.105);
        double broadAge = Math.Pow(Math.Max(Math.Abs(x - 0.5), Math.Abs(y - 0.5)) * 2.0, 3.2);
        return Clamp01(charredEdge * 0.72 + broadAge * 0.28);
    }

    private static double CenterWear(double x, double y)
    {
        double dx = (x - 0.5) * 2.0;
        double dy = (y - 0.5) * 2.0;
        return Clamp01(1.0 - Math.Sqrt(dx * dx + dy * dy));
    }

    private static double ValueNoise(double x, double y, int seed)
    {
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        double tx = Smooth(x - x0);
        double ty = Smooth(y - y0);

        double a = Hash01(x0, y0, seed);
        double b = Hash01(x0 + 1, y0, seed);
        double c = Hash01(x0, y0 + 1, seed);
        double d = Hash01(x0 + 1, y0 + 1, seed);

        return Lerp(Lerp(a, b, tx), Lerp(c, d, tx), ty);
    }

    private static double Hash01(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return h / (double)uint.MaxValue;
        }
    }

    private static double Smooth(double value)
    {
        return value * value * (3.0 - 2.0 * value);
    }

    private static double Lerp(double a, double b, double amount)
    {
        return a + (b - a) * amount;
    }

    private static double Clamp01(double value)
    {
        if (value < 0) return 0;
        if (value > 1) return 1;
        return value;
    }
}

internal readonly record struct Rgb(double R, double G, double B)
{
    public byte RByte => ToByte(R);

    public byte GByte => ToByte(G);

    public byte BByte => ToByte(B);

    public static Rgb Lerp(Rgb a, Rgb b, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        return new Rgb(
            a.R + (b.R - a.R) * amount,
            a.G + (b.G - a.G) * amount,
            a.B + (b.B - a.B) * amount);
    }

    public Rgb Adjust(double factor)
    {
        return new Rgb(R * factor, G * factor, B * factor);
    }

    private static byte ToByte(double value)
    {
        return (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    }
}
