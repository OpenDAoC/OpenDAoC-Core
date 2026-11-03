using System.Globalization;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

if (args.Length < 4)
{
    Console.Error.WriteLine("Usage: zone-map-atlas-render <raw-terrain.png> <water-mask.png> <sector.dat> <output.png> [size]");
    return 1;
}

string rawPath = args[0];
string waterMaskPath = args[1];
string sectorPath = args[2];
string outputPath = args[3];
int size = args.Length >= 5 && int.TryParse(args[4], out int parsedSize) ? parsedSize : 2048;

using Image<Rgba32> raw = Image.Load<Rgba32>(rawPath);
using Image<Rgba32> waterMask = Image.Load<Rgba32>(waterMaskPath);
ForestShape[] forestShapes = ForestShape.Parse(File.ReadAllText(sectorPath)).ToArray();

using Image<Rgba32> map = new(size, size);
RenderBase(raw, waterMask, map);
RenderForestMass(map, waterMask, forestShapes);
RenderTrees(map, waterMask, forestShapes);
AddVignette(map);

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
map.SaveAsPng(outputPath);
Console.WriteLine(outputPath);
return 0;

static void RenderBase(Image<Rgba32> raw, Image<Rgba32> waterMask, Image<Rgba32> map)
{
    for (int y = 0; y < map.Height; y++)
    {
        for (int x = 0; x < map.Width; x++)
        {
            Rgba32 r = Sample(raw, x / (double)map.Width, y / (double)map.Height);
            double luma = (r.R * 0.299 + r.G * 0.587 + r.B * 0.114) / 255.0;
            double noise = ValueNoise(x * 0.020, y * 0.020) * 0.55 + ValueNoise(x * 0.075 + 22, y * 0.075 - 8) * 0.45;
            if (IsWater(waterMask, x, y, map.Width, map.Height))
            {
                byte wr = (byte)Math.Clamp(82 + luma * 22 + noise * 10, 0, 255);
                byte wg = (byte)Math.Clamp(134 + luma * 30 + noise * 12, 0, 255);
                byte wb = (byte)Math.Clamp(138 + luma * 36 + noise * 16, 0, 255);
                map[x, y] = new Rgba32(wr, wg, wb, 255);
            }
            else
            {
                byte lr = (byte)Math.Clamp(132 + luma * 38 + noise * 18, 0, 255);
                byte lg = (byte)Math.Clamp(103 + luma * 30 + noise * 13, 0, 255);
                byte lb = (byte)Math.Clamp(63 + luma * 21 + noise * 9, 0, 255);
                map[x, y] = new Rgba32(lr, lg, lb, 255);
            }
        }
    }

    for (int y = 1; y < map.Height - 1; y++)
    {
        for (int x = 1; x < map.Width - 1; x++)
        {
            bool water = IsWater(waterMask, x, y, map.Width, map.Height);
            if (water == IsWater(waterMask, x - 1, y, map.Width, map.Height)
                && water == IsWater(waterMask, x + 1, y, map.Width, map.Height)
                && water == IsWater(waterMask, x, y - 1, map.Width, map.Height)
                && water == IsWater(waterMask, x, y + 1, map.Width, map.Height))
            {
                continue;
            }

            map[x, y] = AlphaOver(new Rgba32(101, 79, 45, 95), map[x, y]);
        }
    }
}

static void RenderForestMass(Image<Rgba32> map, Image<Rgba32> waterMask, IReadOnlyList<ForestShape> forestShapes)
{
    for (int y = 0; y < map.Height; y += 2)
    {
        for (int x = 0; x < map.Width; x += 2)
        {
            if (IsWater(waterMask, x, y, map.Width, map.Height))
            {
                continue;
            }

            double strength = ForestShape.StrengthAt(forestShapes, x, y, map.Width, map.Height);
            if (strength < 0.24)
            {
                continue;
            }

            double n = ValueNoise(x * 0.014, y * 0.014) * 0.7 + ValueNoise(x * 0.043 + 9, y * 0.043 + 19) * 0.3;
            if (strength + n * 0.18 < 0.34)
            {
                continue;
            }

            byte alpha = (byte)Math.Clamp(26 + strength * 70 + n * 28, 0, 126);
            Rgba32 green = new(
                (byte)Math.Clamp(55 + n * 24, 0, 255),
                (byte)Math.Clamp(94 + n * 38, 0, 255),
                (byte)Math.Clamp(43 + n * 16, 0, 255),
                alpha);

            PaintBlock(map, x, y, 2, green);
        }
    }
}

static void RenderTrees(Image<Rgba32> map, Image<Rgba32> waterMask, IReadOnlyList<ForestShape> forestShapes)
{
    Random random = new(105_4242);
    List<TreeStamp> trees = [];
    for (int y = -16; y < map.Height + 16; y += 13)
    {
        for (int x = -16; x < map.Width + 16; x += 13)
        {
            double jx = x + random.NextDouble() * 18 - 9;
            double jy = y + random.NextDouble() * 18 - 9;
            double strength = ForestShape.StrengthAt(forestShapes, jx, jy, map.Width, map.Height);
            if (strength < 0.31)
            {
                continue;
            }

            double n = ValueNoise(jx * 0.019 + 41, jy * 0.019 - 11);
            double threshold = 0.17 + Math.Clamp((0.58 - strength) * 0.42, 0, 0.25);
            if (n < threshold)
            {
                continue;
            }

            int px = (int)Math.Round(jx);
            int py = (int)Math.Round(jy);
            if (IsWater(waterMask, px, py, map.Width, map.Height))
            {
                continue;
            }

            float height = (float)(15.5 + random.NextDouble() * 7.5 + strength * 5.5);
            trees.Add(new TreeStamp(px, py, height, (float)(random.NextDouble() * 0.28 - 0.14)));
        }
    }

    foreach (TreeStamp tree in trees.OrderBy(t => t.Y))
    {
        DrawConifer(map, tree.X, tree.Y, tree.Height, tree.Lean);
    }
}

static void DrawConifer(Image<Rgba32> image, int x, int y, float h, float lean)
{
    float w = h * 0.54f;
    float lx = lean * h;
    Rgba32 shadow = new(57, 51, 30, 92);
    Rgba32 trunk = new(76, 54, 28, 170);
    Rgba32 dark = new(31, 83, 38, 226);
    Rgba32 mid = new(53, 116, 49, 229);
    Rgba32 light = new(91, 141, 65, 210);
    Rgba32 ink = new(31, 62, 35, 96);

    FillEllipse(image, x + (int)(w * 0.14f), y + (int)(h * 0.22f), w * 0.42f, h * 0.12f, shadow);
    FillRect(image, x - 1, y - (int)(h * 0.08f), x + 1, y + (int)(h * 0.22f), trunk);
    DrawTier(image, x + lx * 0.70f, y - h * 0.65f, w * 0.42f, h * 0.26f, light);
    DrawTier(image, x + lx * 0.45f, y - h * 0.43f, w * 0.56f, h * 0.31f, mid);
    DrawTier(image, x + lx * 0.20f, y - h * 0.18f, w * 0.72f, h * 0.39f, dark);
    DrawTier(image, x - w * 0.07f, y - h * 0.31f, w * 0.38f, h * 0.20f, ink);
}

static void DrawTier(Image<Rgba32> image, float cx, float cy, float halfWidth, float height, Rgba32 color)
{
    float topY = cy - height * 0.55f;
    float baseY = cy + height * 0.45f;
    DrawTriangle(image, cx, topY, cx - halfWidth, baseY, cx + halfWidth, baseY, color);
    FillEllipse(image, (int)Math.Round(cx - halfWidth * 0.30f), (int)Math.Round(baseY - height * 0.06f), halfWidth * 0.38f, height * 0.16f, WithAlpha(color, (byte)(color.A * 0.78)));
    FillEllipse(image, (int)Math.Round(cx + halfWidth * 0.22f), (int)Math.Round(baseY - height * 0.07f), halfWidth * 0.42f, height * 0.15f, WithAlpha(color, (byte)(color.A * 0.70)));
}

static void AddVignette(Image<Rgba32> map)
{
    double cx = map.Width / 2.0;
    double cy = map.Height / 2.0;
    double max = Math.Sqrt(cx * cx + cy * cy);
    for (int y = 0; y < map.Height; y++)
    {
        for (int x = 0; x < map.Width; x++)
        {
            double d = Math.Sqrt(Math.Pow(x - cx, 2) + Math.Pow(y - cy, 2)) / max;
            double edge = Math.Clamp((d - 0.46) / 0.54, 0, 1);
            Rgba32 shade = new(65, 45, 25, (byte)(edge * edge * 72));
            map[x, y] = AlphaOver(shade, map[x, y]);
        }
    }
}

static Rgba32 Sample(Image<Rgba32> image, double u, double v)
{
    int x = Math.Clamp((int)Math.Round(u * (image.Width - 1)), 0, image.Width - 1);
    int y = Math.Clamp((int)Math.Round(v * (image.Height - 1)), 0, image.Height - 1);
    return image[x, y];
}

static bool IsWater(Image<Rgba32> mask, double x, double y, int targetWidth, int targetHeight)
{
    int mx = Math.Clamp((int)Math.Round(x * (mask.Width - 1) / Math.Max(1, targetWidth - 1.0)), 0, mask.Width - 1);
    int my = Math.Clamp((int)Math.Round(y * (mask.Height - 1) / Math.Max(1, targetHeight - 1.0)), 0, mask.Height - 1);
    return mask[mx, my].R > 18;
}

static void PaintBlock(Image<Rgba32> image, int x, int y, int size, Rgba32 color)
{
    for (int yy = y; yy < y + size && yy < image.Height; yy++)
    {
        for (int xx = x; xx < x + size && xx < image.Width; xx++)
        {
            image[xx, yy] = AlphaOver(color, image[xx, yy]);
        }
    }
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

static Rgba32 WithAlpha(Rgba32 color, byte alpha) => new(color.R, color.G, color.B, alpha);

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

internal readonly record struct TreeStamp(int X, int Y, float Height, float Lean);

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
            yield return circle
                ? new ForestShape(true, x1, y1, 0, 0, x2)
                : new ForestShape(false, Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2), 0);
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
                strength = 1.0 - (dist - shape.Radius) / 3400.0;
            }
            else
            {
                double dx = Math.Max(Math.Max(shape.X1 - sx, 0), sx - shape.X2);
                double dy = Math.Max(Math.Max(shape.Y1 - sy, 0), sy - shape.Y2);
                double outside = Math.Sqrt(dx * dx + dy * dy);
                double insideEdge = Math.Min(Math.Min(sx - shape.X1, shape.X2 - sx), Math.Min(sy - shape.Y1, shape.Y2 - sy));
                strength = outside > 0
                    ? 0.78 - outside / 3600.0
                    : 0.76 + Math.Clamp(insideEdge / 2400.0, 0, 0.24);
            }

            best = Math.Max(best, Math.Clamp(strength, 0, 1));
        }

        return best;
    }

    private static double ParseNumber(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}
