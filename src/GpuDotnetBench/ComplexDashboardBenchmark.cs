using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Vector;
using Silk.NET.WebGPU;
using SkiaSharp;

namespace GpuDotnetBench;

internal static class ComplexDashboardBenchmark
{
    private const int BaseWidth = 1920;
    private const int BaseHeight = 1080;

    private static readonly uint[] Palette =
    [
        0x08111fff, 0x0f1b2dff, 0x17263cff, 0x22344dff,
        0x2f80edff, 0x56ccf2ff, 0x27ae60ff, 0xf2c94cff,
        0xf2994aff, 0xeb5757ff, 0x9b51e0ff, 0x6fcf97ff,
        0xe7eef8ff, 0x9aacbfff, 0x52667dff, 0x152238ff,
        0x2f80ed08, 0x56ccf208, 0x27ae6008, 0xf2c94c08,
        0xf2994a08, 0xeb575708, 0x9b51e008, 0x6fcf9708,
    ];

    private static readonly SolidColorBrush[] Brushes = Palette
        .Select(color => new SolidColorBrush(color))
        .ToArray();

    public static int Run(string[] args, bool extreme)
    {
        try
        {
            var width = extreme ? 3840 : BaseWidth;
            var height = extreme ? 2160 : BaseHeight;
            var warmupFrames = extreme ? 3 : 30;
            var cachedGpuFrames = extreme ? 200 : 1_000;
            var rebuiltGpuFrames = extreme ? 10 : 100;
            var skiaCpuFrames = extreme ? 10 : 500;
            var skiaGpuFrames = extreme ? 200 : 500;
            var defaultOutput = extreme ? "progpu-extreme-comparison" : "progpu-complex-comparison";
            var outputDirectory = Path.GetFullPath(
                args.ElementAtOrDefault(0) ?? Path.Combine("rendered", defaultOutput));
            Directory.CreateDirectory(outputDirectory);

            var primitives = extreme ? BuildExtremeDashboard() : BuildDashboard();
            var visual = new DashboardVisual(primitives, width);

            var gpuInitStarted = Stopwatch.GetTimestamp();
            using var gpu = new WgpuContext();
            gpu.Initialize(null);
            var gpuInitMs = Stopwatch.GetElapsedTime(gpuInitStarted).TotalMilliseconds;

            const TextureFormat textureFormat = TextureFormat.Rgba8Unorm;
            using var compositor = new Compositor(gpu, textureFormat);
            using var texture = new GpuTexture(
                gpu,
                (uint)width,
                (uint)height,
                textureFormat,
                TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                "Complex GPU-resident dashboard");

            var skiaInfo = new SKImageInfo(
                width,
                height,
                SKColorType.Rgba8888,
                SKAlphaType.Premul,
                SKColorSpace.CreateSrgb());
            using var skiaSurface = SKSurface.Create(skiaInfo)
                ?? throw new InvalidOperationException("SkiaSharp could not create the dashboard surface.");
            using var skiaPaint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

            var skiaGpuInitStarted = Stopwatch.GetTimestamp();
            using var skiaGpu = new SkiaGpuRenderer(width, height);
            var skiaGpuInitMs = Stopwatch.GetElapsedTime(skiaGpuInitStarted).TotalMilliseconds;
            using var skiaGpuPaint = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

            RenderGpu(compositor, gpu, texture, visual, width, height, animationFrame: 0);
            for (var frame = 0; frame < warmupFrames; frame++)
            {
                RenderGpu(compositor, gpu, texture, visual, width, height, animationFrame: null);
                DrawSkia(skiaSurface.Canvas, skiaPaint, primitives, width, animationFrame: 0);
                skiaSurface.Canvas.Flush();
                DrawSkia(skiaGpu.Canvas, skiaGpuPaint, primitives, width, animationFrame: 0);
                skiaGpu.FlushAndWait();
            }
            if (extreme)
            {
                for (var frame = warmupFrames; frame < 30; frame++)
                {
                    DrawSkia(skiaGpu.Canvas, skiaGpuPaint, primitives, width, animationFrame: frame);
                    skiaGpu.FlushAndWait();
                }
            }

            var cachedGpu = Measure(cachedGpuFrames, _ =>
                RenderGpu(compositor, gpu, texture, visual, width, height, animationFrame: null));

            var rebuiltGpu = Measure(rebuiltGpuFrames, frame =>
                RenderGpu(compositor, gpu, texture, visual, width, height, animationFrame: frame));

            var skiaRedraw = Measure(skiaCpuFrames, frame =>
            {
                DrawSkia(skiaSurface.Canvas, skiaPaint, primitives, width, frame);
                skiaSurface.Canvas.Flush();
            });

            var skiaGpuRedraw = Measure(skiaGpuFrames, frame =>
            {
                DrawSkia(skiaGpu.Canvas, skiaGpuPaint, primitives, width, frame);
                skiaGpu.FlushAndWait();
            });

            const int finalAnimationFrame = 137;
            RenderGpu(compositor, gpu, texture, visual, width, height, finalAnimationFrame);
            var proGpuBytes = texture.ReadPixels();
            DrawSkia(skiaSurface.Canvas, skiaPaint, primitives, width, finalAnimationFrame);
            skiaSurface.Canvas.Flush();
            var skiaBytes = CopySurface(skiaSurface, width * height * 4);
            DrawSkia(skiaGpu.Canvas, skiaGpuPaint, primitives, width, finalAnimationFrame);
            skiaGpu.FlushAndWait();
            var skiaGpuBytes = skiaGpu.ReadPixels();
            ValidateBuffer(proGpuBytes, "ProGPU", width * height * 4);
            ValidateBuffer(skiaBytes, "SkiaSharp", width * height * 4);
            ValidateBuffer(skiaGpuBytes, "SkiaSharp GPU", width * height * 4);

            var difference = Compare(proGpuBytes, skiaBytes);
            var gpuDifference = Compare(proGpuBytes, skiaGpuBytes);
            var prefix = extreme ? "extreme" : "complex";
            var proGpuPath = Path.Combine(outputDirectory, $"{prefix}-progpu.png");
            var skiaPath = Path.Combine(outputDirectory, $"{prefix}-skiasharp.png");
            var skiaGpuPath = Path.Combine(outputDirectory, $"{prefix}-skiasharp-gpu.png");
            var sideBySidePath = Path.Combine(outputDirectory, $"{prefix}-side-by-side.png");
            var gpuSideBySidePath = Path.Combine(outputDirectory, $"{prefix}-gpu-side-by-side.png");
            SaveRgba(proGpuBytes, skiaInfo, proGpuPath);
            SaveRgba(skiaBytes, skiaInfo, skiaPath);
            SaveRgba(skiaGpuBytes, skiaInfo, skiaGpuPath);
            SaveSideBySide(proGpuBytes, skiaBytes, skiaInfo, sideBySidePath);
            SaveSideBySide(proGpuBytes, skiaGpuBytes, skiaInfo, gpuSideBySidePath);

            Console.WriteLine(
                $"Workload: {width}x{height} RGBA8 dashboard, {primitives.Count + 1:N0} rectangles, " +
                $"GPU-resident output, no timed readback{(extreme ? ", 2,400 translucent layers" : string.Empty)}");
            Console.WriteLine(
                "ProGPU: 0.1.0-preview.12, WebGPU, retained scene, " +
                "HighPerformance adapter request, net10.0");
            Console.WriteLine("SkiaSharp: 4.151.1, CPU raster full redraw, net10.0");
            Console.WriteLine(
                $"SkiaSharp GPU: 4.151.1, Direct3D 12, renderer={skiaGpu.Renderer}, " +
                $"dedicated-vram={skiaGpu.DedicatedVideoMemoryBytes / (1024 * 1024)} MiB, net10.0");
            Console.WriteLine($"ProGPU cold WgpuContext.Initialize: {gpuInitMs:F3} ms");
            Console.WriteLine($"SkiaSharp GPU cold context+surface init: {skiaGpuInitMs:F3} ms");
            Console.WriteLine($"ProGPU cached scene render+WaitIdle frames={cachedGpuFrames}: {cachedGpu}");
            Console.WriteLine($"ProGPU invalidated scene render+WaitIdle frames={rebuiltGpuFrames}: {rebuiltGpu}");
            Console.WriteLine($"SkiaSharp full redraw+Flush frames={skiaCpuFrames}: {skiaRedraw}");
            Console.WriteLine($"SkiaSharp GPU full redraw+Flush(sync) frames={skiaGpuFrames}: {skiaGpuRedraw}");
            Console.WriteLine(
                $"Speedup over SkiaSharp CPU: cached={skiaRedraw.AverageMs / cachedGpu.AverageMs:F2}x, " +
                $"invalidated={skiaRedraw.AverageMs / rebuiltGpu.AverageMs:F2}x");
            Console.WriteLine(
                $"GPU time ratio SkiaSharp/ProGPU: cached={skiaGpuRedraw.AverageMs / cachedGpu.AverageMs:F2}x, " +
                $"invalidated={skiaGpuRedraw.AverageMs / rebuiltGpu.AverageMs:F2}x " +
                "(above 1 favors ProGPU; below 1 favors SkiaSharp)");
            Console.WriteLine(
                $"Pixel comparison: mean_abs_error={difference.MeanAbsoluteError:F3}, " +
                $"pixels_with_any_difference={difference.DifferentPixelPercent:F2}%, " +
                $"maximum_channel_error={difference.MaximumChannelError}");
            Console.WriteLine(
                $"GPU pixel comparison: mean_abs_error={gpuDifference.MeanAbsoluteError:F3}, " +
                $"pixels_with_any_difference={gpuDifference.DifferentPixelPercent:F2}%, " +
                $"maximum_channel_error={gpuDifference.MaximumChannelError}");
            Console.WriteLine($"ProGPU image: {proGpuPath}");
            Console.WriteLine($"SkiaSharp image: {skiaPath}");
            Console.WriteLine($"SkiaSharp GPU image: {skiaGpuPath}");
            Console.WriteLine($"Side by side: {sideBySidePath}");
            Console.WriteLine($"GPU side by side: {gpuSideBySidePath}");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL: {error}");
            return 1;
        }
    }

    private static List<DashboardRect> BuildDashboard()
    {
        var result = new List<DashboardRect>(6_000);
        Add(result, 0, 0, BaseWidth, BaseHeight, 0);
        Add(result, 0, 0, BaseWidth, 72, 1);
        Add(result, 0, 72, 216, BaseHeight - 72, 1);
        Add(result, 24, 20, 150, 24, 4);

        for (var index = 0; index < 14; index++)
        {
            Add(result, 22, 104 + index * 58, 172, 38, index % 4 == 0 ? 2 : 15);
            Add(result, 36, 118 + index * 58, 18, 10, 4 + index % 8);
            Add(result, 66, 117 + index * 58, 96, 12, 13);
        }

        const float contentX = 240;
        const float contentWidth = 1656;
        const float gap = 16;
        var cardWidth = (contentWidth - gap * 5) / 6;
        for (var card = 0; card < 6; card++)
        {
            var x = contentX + card * (cardWidth + gap);
            Add(result, x, 96, cardWidth, 132, 1);
            Add(result, x + 16, 112, 88, 10, 13);
            Add(result, x + 16, 136, 132, 24, 12);
            for (var bar = 0; bar < 42; bar++)
            {
                var height = 12 + Hash(card, bar, 1) % 42;
                Add(result, x + 16 + bar * 5.35f, 212 - height, 3.6f, height, 4 + card % 8);
            }
        }

        var chartWidth = (contentWidth - gap * 2) / 3;
        for (var chart = 0; chart < 3; chart++)
        {
            var x = contentX + chart * (chartWidth + gap);
            const float y = 244;
            const float chartHeight = 346;
            Add(result, x, y, chartWidth, chartHeight, 1);
            Add(result, x + 18, y + 18, 122, 12, 12);
            for (var grid = 0; grid < 12; grid++)
            {
                Add(result, x + 18, y + 54 + grid * 22, chartWidth - 36, 1, 3);
            }
            for (var column = 0; column < 180; column++)
            {
                var height = 18 + Hash(chart, column, 2) % 230;
                Add(
                    result,
                    x + 18 + column * ((chartWidth - 36) / 180),
                    y + chartHeight - 22 - height,
                    1.8f,
                    height,
                    4 + (column / 30 + chart) % 8);
            }
        }

        Add(result, contentX, 606, 800, 450, 1);
        Add(result, contentX + 18, 624, 138, 12, 12);
        const int heatColumns = 64;
        const int heatRows = 32;
        for (var row = 0; row < heatRows; row++)
        {
            for (var column = 0; column < heatColumns; column++)
            {
                Add(
                    result,
                    contentX + 18 + column * 11.8f,
                    654 + row * 11.8f,
                    9.5f,
                    9.5f,
                    4 + Hash(row, column, 3) % 8);
            }
        }

        const float tableX = 1056;
        const float tableWidth = 840;
        Add(result, tableX, 606, tableWidth, 450, 1);
        Add(result, tableX + 18, 624, 160, 12, 12);
        for (var row = 0; row < 28; row++)
        {
            var y = 652 + row * 13.5f;
            Add(result, tableX + 18, y, tableWidth - 36, 1, 3);
            Add(result, tableX + 24, y + 3, 68, 5, 13);
            Add(result, tableX + 112, y + 3, 112, 5, 14);
            for (var cell = 0; cell < 16; cell++)
            {
                Add(
                    result,
                    tableX + 246 + cell * 34,
                    y + 2,
                    22,
                    7,
                    4 + Hash(row, cell, 4) % 8);
            }
        }

        for (var overlay = 0; overlay < 1_800; overlay++)
        {
            var x = contentX + Hash(overlay, 17, 5) % 1628;
            var y = 82 + Hash(overlay, 29, 6) % 956;
            Add(result, x, y, 2 + overlay % 3, 2 + (overlay / 3) % 3, 4 + overlay % 8);
        }

        return result;
    }

    private static List<DashboardRect> BuildExtremeDashboard()
    {
        var dashboard = BuildDashboard();
        var result = new List<DashboardRect>(dashboard.Count + 2_400);
        foreach (var primitive in dashboard)
        {
            result.Add(primitive with
            {
                X = primitive.X * 2,
                Y = primitive.Y * 2,
                Width = primitive.Width * 2,
                Height = primitive.Height * 2,
            });
        }

        for (var index = 0; index < 2_400; index++)
        {
            var x = Hash(index, 43, 7) % 3_600;
            var y = Hash(index, 71, 8) % 1_980;
            Add(
                result,
                x,
                y,
                240 + Hash(index, 11, 9) % 720,
                160 + Hash(index, 19, 10) % 480,
                16 + Hash(index, 31, 11) % 8);
        }

        return result;
    }

    private static int Hash(int x, int y, int seed)
    {
        unchecked
        {
            var value = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(seed * 83492791);
            value ^= value >> 13;
            value *= 1274126177;
            return (int)(value & 0x7fffffff);
        }
    }

    private static void Add(
        List<DashboardRect> result,
        float x,
        float y,
        float width,
        float height,
        int paletteIndex) =>
        result.Add(new DashboardRect(x, y, width, height, paletteIndex));

    private static void RenderGpu(
        Compositor compositor,
        WgpuContext gpu,
        GpuTexture texture,
        DashboardVisual visual,
        int width,
        int height,
        int? animationFrame)
    {
        if (animationFrame is not null)
        {
            visual.SetAnimationFrame(animationFrame.Value);
        }
        compositor.RenderOffscreen(
            visual,
            (uint)width,
            (uint)height,
            texture,
            padding: 0,
            dpiScale: 1,
            clearColor: Vector4.One);
        gpu.WaitIdle();
    }

    private static void DrawSkia(
        SKCanvas canvas,
        SKPaint paint,
        IReadOnlyList<DashboardRect> primitives,
        int width,
        int animationFrame)
    {
        canvas.Clear(SKColors.White);
        foreach (var primitive in primitives)
        {
            paint.Color = ToSkiaColor(Palette[primitive.PaletteIndex]);
            canvas.DrawRect(primitive.X, primitive.Y, primitive.Width, primitive.Height, paint);
        }
        paint.Color = ToSkiaColor(Palette[9]);
        canvas.DrawRect(240 + animationFrame % Math.Max(1, width - 300), 78, 24, 6, paint);
    }

    private static SKColor ToSkiaColor(uint rgba) => new(
        (byte)(rgba >> 24),
        (byte)(rgba >> 16),
        (byte)(rgba >> 8),
        (byte)rgba);

    private static byte[] CopySurface(SKSurface surface, int byteCount)
    {
        using var pixmap = surface.PeekPixels()
            ?? throw new InvalidOperationException("SkiaSharp could not expose dashboard pixels.");
        var bytes = new byte[byteCount];
        Marshal.Copy(pixmap.GetPixels(), bytes, 0, bytes.Length);
        return bytes;
    }

    private static void ValidateBuffer(byte[] bytes, string renderer, int expectedByteCount)
    {
        if (bytes.Length != expectedByteCount)
        {
            throw new InvalidOperationException(
                $"{renderer} returned {bytes.Length} bytes; expected {expectedByteCount}.");
        }
        if (bytes.All(value => value == bytes[0]))
        {
            throw new InvalidOperationException($"{renderer} returned a uniform dashboard image.");
        }
    }

    private static Timing Measure(int iterations, Action<int> action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var samples = new double[iterations];
        for (var index = 0; index < iterations; index++)
        {
            var started = Stopwatch.GetTimestamp();
            action(index);
            samples[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(samples);
        return new Timing(
            samples.Average(),
            samples[(int)Math.Ceiling(samples.Length * 0.50) - 1],
            samples[(int)Math.Ceiling(samples.Length * 0.95) - 1],
            samples[^1]);
    }

    private static PixelDifference Compare(byte[] left, byte[] right)
    {
        long totalAbsoluteError = 0;
        var differentPixels = 0;
        var maximumChannelError = 0;
        for (var offset = 0; offset < left.Length; offset += 4)
        {
            var different = false;
            for (var channel = 0; channel < 4; channel++)
            {
                var delta = Math.Abs(left[offset + channel] - right[offset + channel]);
                totalAbsoluteError += delta;
                maximumChannelError = Math.Max(maximumChannelError, delta);
                different |= delta != 0;
            }
            differentPixels += different ? 1 : 0;
        }
        return new PixelDifference(
            (double)totalAbsoluteError / left.Length,
            differentPixels * 100.0 / (left.Length / 4),
            maximumChannelError);
    }

    private static void SaveRgba(byte[] bytes, SKImageInfo info, string path)
    {
        using var bitmap = new SKBitmap(info);
        Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }

    private static void SaveSideBySide(byte[] left, byte[] right, SKImageInfo info, string path)
    {
        using var leftBitmap = new SKBitmap(info);
        using var rightBitmap = new SKBitmap(info);
        Marshal.Copy(left, 0, leftBitmap.GetPixels(), left.Length);
        Marshal.Copy(right, 0, rightBitmap.GetPixels(), right.Length);
        var combinedInfo = new SKImageInfo(info.Width * 2 + 8, info.Height, info.ColorType, info.AlphaType);
        using var combined = SKSurface.Create(combinedInfo)
            ?? throw new InvalidOperationException("SkiaSharp could not create the dashboard comparison image.");
        combined.Canvas.Clear(SKColors.Black);
        combined.Canvas.DrawBitmap(leftBitmap, 0, 0, new SKSamplingOptions(), null);
        combined.Canvas.DrawBitmap(rightBitmap, info.Width + 8, 0, new SKSamplingOptions(), null);
        combined.Canvas.Flush();
        using var image = combined.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }

    private readonly record struct DashboardRect(
        float X,
        float Y,
        float Width,
        float Height,
        int PaletteIndex);

    private sealed record Timing(double AverageMs, double MedianMs, double P95Ms, double MaxMs)
    {
        public override string ToString() =>
            $"avg={AverageMs:F4} ms, median={MedianMs:F4} ms, " +
            $"p95={P95Ms:F4} ms, max={MaxMs:F4} ms";
    }

    private sealed record PixelDifference(
        double MeanAbsoluteError,
        double DifferentPixelPercent,
        int MaximumChannelError);

    private sealed class DashboardVisual(
        IReadOnlyList<DashboardRect> primitives,
        int width) : Visual
    {
        private int _animationFrame;

        public void SetAnimationFrame(int animationFrame)
        {
            _animationFrame = animationFrame;
            Invalidate();
        }

        public override void OnRender(DrawingContext context)
        {
            foreach (var primitive in primitives)
            {
                context.DrawRectangle(
                    Brushes[primitive.PaletteIndex],
                    null,
                    new Rect(primitive.X, primitive.Y, primitive.Width, primitive.Height));
            }
            context.DrawRectangle(
                Brushes[9],
                null,
                new Rect(240 + _animationFrame % Math.Max(1, width - 300), 78, 24, 6));
        }
    }
}
