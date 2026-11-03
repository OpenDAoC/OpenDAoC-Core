using System.Globalization;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

if (args.Length < 4)
{
    Console.Error.WriteLine("Usage: zone-map-forest-fill <input.png> <water-mask.png> <sector.dat> <output.png>");
    return 1;
}

string inputPath = args[0];
string waterMaskPath = args[1];
string sectorPath = args[2];
string outputPath = args[3];

using Image<Rgba32> image = Image.Load<Rgba32>(inputPath);
using Image<Rgba32> waterMask = Image.Load<Rgba32>(waterMaskPath);

ForestShape[] shapes = ForestShape.Parse(File.ReadAllText(sectorPath)).ToArray();
if (shapes.Length == 0)
{
    Console.Error.WriteLine("No forest shapes were found in sector data.");
    return 1;
}

int width = image.Width;
int height = image.Height;
Random random = new(105_2026);

for (int y = -20; y < height + 20; y += 15)
{
    for (int x = -20; x < width + 20; x += 15)
    {
        double jx = x + random.NextDouble() * 20 - 10;
        double jy = y + random.NextDouble() * 20 - 10;
        double strength = ForestShape.StrengthAt(shapes, jx, jy, width, height);
        if (strength < 0.34)
        {
            continue;
        }

        double noise = ValueNoise(jx * 0.020, jy * 0.020) * 0.6 + ValueNoise(jx * 0.055 + 31, jy * 0.055 - 17) * 0.4;
        double keep = 0.97 - Math.Clamp((0.62 - strength) * 0.75, 0, 0.35);
        if (noise > keep)
        {
            continue;
        }

        int px = (int)Math.Round(jx);
        int py = (int)Math.Round(jy);
        if (IsWater(waterMask, px, py, width, height))
        {
            continue;
        }

        if (HasStrongGreenNearby(image, px, py, 8) && random.NextDouble() < 0.45)
        {
            continue;
        }

        float size = (float)(19 + random.NextDouble() * 10 + strength * 4);
        DrawTree(image, px, py, size, random);
    }
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
image.SaveAsPng(outputPath);
Console.WriteLine(outputPath);
return 0;

static bool IsWater(Image<Rgba32> mask, int x, int y, int targetWidth, int targetHeight)
{
    int mx = Math.Clamp((int)Math.Round(x * (mask.Width - 1) / (double)Math.Max(1, targetWidth - 1)), 0, mask.Width - 1);
    int my = Math.Clamp((int)Math.Round(y * (mask.Height - 1) / (double)Math.Max(1, targetHeight - 1)), 0, mask.Height - 1);
    return mask[mx, my].R > 18;
}

static bool HasStrongGreenNearby(Image<Rgba32> image, int cx, int cy, int radius)
{
    int count = 0;
    int samples = 0;
    for (int y = Math.Max(0, cy - radius); y <= Math.Min(image.Height - 1, cy + radius); y += 3)
    {
        for (int x = Math.Max(0, cx - radius); x <= Math.Min(image.Width - 1, cx + radius); x += 3)
        {
            Rgba32 c = image[x, y];
            if (c.G > c.R + 18 && c.G > c.B + 20 && c.G > 80)
            {
                count++;
            }

            samples++;
        }
    }

    return samples > 0 && count / (double)samples > 0.12;
}

static void DrawTree(Image<Rgba32> image, int x, int y, float h, Random random)
{
    float w = h * (0.44f + (float)random.NextDouble() * 0.16f);
    Rgba32 shadow = new(82, 96, 47, 72);
    Rgba32 trunk = new(92, 70, 38, 155);
    Rgba32 dark = new(43, 99, 45, 218);
    Rgba32 mid = new(70, 137, 58, 224);
    Rgba32 light = new(106, 157, 72, 196);

    FillEllipse(image, x + (int)(w * 0.10f), y + (int)(h * 0.24f), w * 0.45f, h * 0.16f, shadow);
    FillRect(image, x - 1, y - (int)(h * 0.10f), x + 1, y + (int)(h * 0.28f), trunk);

    DrawTriangle(image, x, y - h * 0.72f, x - w * 0.42f, y - h * 0.34f, x + w * 0.42f, y - h * 0.34f, light);
    DrawTriangle(image, x, y - h * 0.54f, x - w * 0.55f, y - h * 0.13f, x + w * 0.55f, y - h * 0.13f, mid);
    DrawTriangle(image, x, y - h * 0.30f, x - w * 0.68f, y + h * 0.18f, x + w * 0.68f, y + h * 0.18f, dark);
    DrawTriangle(image, x - w * 0.08f, y - h * 0.50f, x - w * 0.46f, y - h * 0.17f, x + w * 0.24f, y - h * 0.19f, new Rgba32(35, 89, 42, 115));
}

static void DrawTriangle(Image<Rgba32> image, float x1, float y1, float x2, float y2, float x3, float y3, Rgba32 color)
{
    int minX = Math.Max(0, (int)Math.Floor(Math.Min(x1, Math.Min(x2, x3))));
    int maxX = Math.Min(image.Width - 1, (int)Math.Ceiling(Math.Max(x1, Math.Max(x2, x3))));
    int minY = Math.Max(0, (int)Math.Floor(Math.Min(y1, Math.Min(y2, y3))));
    int maxY = Math.Min(image.Height - 1, (int)Math.Ceiling(Math.Max(y1, Math.Max(y2, y3))));
    float area = Edge(x1, y1, x2, y2, x3, y3);
    if (Math.Abs(area) < 0.001f)
    {
        return;
    }

    for (int y = minY; y <= maxY; y++)
    {
        for (int x = minX; x <= maxX; x++)
        {
            float w1 = Edge(x2, y2, x3, y3, x + 0.5f, y + 0.5f) / area;
            float w2 = Edge(x3, y3, x1, y1, x + 0.5f, y + 0.5f) / area;
            float w3 = Edge(x1, y1, x2, y2, x + 0.5f, y + 0.5f) / area;
            if (w1 >= 0 && w2 >= 0 && w3 >= 0)
            {
                image[x, y] = AlphaOver(color, image[x, y]);
            }
        }
    }
}

static float Edge(float ax, float ay, float bx, float by, float px, float py) => (px - ax) * (by - ay) - (py - ay) * (bx - ax);

static void FillEllipse(Image<Rgba32> image, int cx, int cy, float rx, float ry, Rgba32 color)
{
    int minX = Math.Max(0, (int)Math.Floor(cx - rx));
    int maxX = Math.Min(image.Width - 1, (int)Math.Ceiling(cx + rx));
    int minY = Math.Max(0, (int)Math.Floor(cy - ry));
    int maxY = Math.Min(image.Height - 1, (int)Math.Ceiling(cy + ry));
    for (int y = minY; y <= maxY; y++)
    {
        for (int x = minX; x <= maxX; x++)
        {
            double dx = (x - cx) / rx;
            double dy = (y - cy) / ry;
            if (dx * dx + dy * dy <= 1)
            {
                image[x, y] = AlphaOver(color, image[x, y]);
            }
        }
    }
}

static void FillRect(Image<Rgba32> image, int x1, int y1, int x2, int y2, Rgba32 color)
{
    for (int y = Math.Max(0, y1); y <= Math.Min(image.Height - 1, y2); y++)
    {
        for (int x = Math.Max(0, x1); x <= Math.Min(image.Width - 1, x2); x++)
        {
            image[x, y] = AlphaOver(color, image[x, y]);
        }
    }
}

static Rgba32 AlphaOver(Rgba32 fg, Rgba32 bg)
{
    float a = fg.A / 255f;
    return new Rgba32(
        (byte)Math.Clamp(fg.R * a + bg.R * (1 - a), 0, 255),
        (byte)Math.Clamp(fg.G * a + bg.G * (1 - a), 0, 255),
        (byte)Math.Clamp(fg.B * a + bg.B * (1 - a), 0, 255),
        255);
}

static double ValueNoise(double x, double y)
{
    int xi = (int)Math.Floor(x);
    int yi = (int)Math.Floor(y);
    double xf = x - xi;
    double yf = y - yi;
    double u = xf * xf * (3 - 2 * xf);
    double v = yf * yf * (3 - 2 * yf);
    return Lerp(Lerp(Hash01(xi, yi), Hash01(xi + 1, yi), u), Lerp(Hash01(xi, yi + 1), Hash01(xi + 1, yi + 1), u), v);
}

static double Lerp(double a, double b, double t) => a + (b - a) * t;

static double Hash01(int x, int y)
{
    unchecked
    {
        uint h = (uint)(x * 374761393 + y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177;
        return (h ^ (h >> 16)) / (double)uint.MaxValue;
    }
}

internal readonly record struct ForestShape(bool Circle, double X1, double Y1, double X2, double Y2, double Radius)
{
    private static readonly Regex ShapeRegex = new(@"^(rect|circle)\d+=(\d+),\s*(\d+)(?:,\s*(\d+),\s*(\d+))?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IEnumerable<ForestShape> Parse(string sector)
    {
        bool inForest = false;
        foreach (string raw in sector.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                inForest = line.Equals("[forest]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inForest)
            {
                continue;
            }

            Match match = ShapeRegex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            bool circle = match.Groups[1].Value.Equals("circle", StringComparison.OrdinalIgnoreCase);
            double x1 = ParseNumber(match.Groups[2].Value);
            double y1 = ParseNumber(match.Groups[3].Value);
            double x2 = match.Groups[4].Success ? ParseNumber(match.Groups[4].Value) : x1;
            double y2 = match.Groups[5].Success ? ParseNumber(match.Groups[5].Value) : y1;

            if (circle)
            {
                yield return new ForestShape(true, x1, y1, 0, 0, x2);
            }
            else
            {
                yield return new ForestShape(false, Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2), 0);
            }
        }
    }

    public static double StrengthAt(IReadOnlyList<ForestShape> shapes, double x, double y, int width, int height)
    {
        double sx = x * 65536.0 / width;
        double sy = y * 65536.0 / height;
        double best = 0;
        foreach (ForestShape shape in shapes)
        {
            double strength;
            if (shape.Circle)
            {
                double dist = Math.Sqrt(Math.Pow(sx - shape.X1, 2) + Math.Pow(sy - shape.Y1, 2));
                strength = 1.0 - (dist - shape.Radius) / 2600.0;
            }
            else
            {
                double dx = Math.Max(Math.Max(shape.X1 - sx, 0), sx - shape.X2);
                double dy = Math.Max(Math.Max(shape.Y1 - sy, 0), sy - shape.Y2);
                double outside = Math.Sqrt(dx * dx + dy * dy);
                double insideEdge = Math.Min(Math.Min(sx - shape.X1, shape.X2 - sx), Math.Min(sy - shape.Y1, shape.Y2 - sy));
                strength = outside > 0
                    ? 0.72 - outside / 2800.0
                    : 0.72 + Math.Clamp(insideEdge / 1800.0, 0, 0.28);
            }

            best = Math.Max(best, Math.Clamp(strength, 0, 1));
        }

        return best;
    }

    private static double ParseNumber(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}
