using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Vector;
using Silk.NET.WebGPU;
using SkiaSharp;

namespace GpuDotnetBench;

internal static class Program
{
    private const int Width = 587;
    private const int Height = 373;
    private const int ByteCount = Width * Height * 4;
    private const float RenderScale = 96.0f / 72.0f;
    private const int WarmupFrames = 30;
    private const int ProGpuCompleteFrames = 1_000;
    private const int ProGpuReadbackFrames = 250;
    private const int SkiaDrawFrames = 10_000;
    private const int SkiaCopyFrames = 1_000;
    private const int SkiaGpuFrames = 1_000;
    private const int ValueFrameCount = 1_024;

    private static readonly int[][] ValueFrames = Enumerable.Range(0, ValueFrameCount)
        .Select(Values)
        .ToArray();

    private static readonly SKColor[] SkiaColors =
    [
        new(0x25, 0x63, 0xeb),
        new(0x16, 0xa3, 0x4a),
        new(0xea, 0x58, 0x0c),
        new(0x93, 0x33, 0xea),
    ];

    public static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--complex", StringComparison.OrdinalIgnoreCase))
        {
            return ComplexDashboardBenchmark.Run(args.Skip(1).ToArray(), extreme: false);
        }
        if (args.Length > 0 && string.Equals(args[0], "--extreme", StringComparison.OrdinalIgnoreCase))
        {
            return ComplexDashboardBenchmark.Run(args.Skip(1).ToArray(), extreme: true);
        }

        try
        {
            var outputDirectory = Path.GetFullPath(
                args.ElementAtOrDefault(0) ?? Path.Combine("rendered", "simple"));
            Directory.CreateDirectory(outputDirectory);

            var gpuInitStarted = Stopwatch.GetTimestamp();
            using var gpu = new WgpuContext();
            gpu.Initialize(null);
            var gpuInitMs = Stopwatch.GetElapsedTime(gpuInitStarted).TotalMilliseconds;

            const TextureFormat textureFormat = TextureFormat.Rgba8Unorm;
            using var compositor = new Compositor(gpu, textureFormat);
            using var texture = new GpuTexture(
                gpu,
                Width,
                Height,
                textureFormat,
                TextureUsage.RenderAttachment | TextureUsage.CopySrc,
                "GPU bar graph comparison target");
            var visual = new BarGraphVisual();

            var skiaInfo = new SKImageInfo(
                Width,
                Height,
                SKColorType.Rgba8888,
                SKAlphaType.Premul,
                SKColorSpace.CreateSrgb());
            using var skiaSurface = SKSurface.Create(skiaInfo)
                ?? throw new InvalidOperationException("SkiaSharp could not create the comparison surface.");
            using var skiaFillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            using var skiaStrokePaint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(0x1f, 0x29, 0x37),
                StrokeWidth = RenderScale,
            };

            var skiaGpuInitStarted = Stopwatch.GetTimestamp();
            using var skiaGpu = new SkiaGpuRenderer(Width, Height);
            var skiaGpuInitMs = Stopwatch.GetElapsedTime(skiaGpuInitStarted).TotalMilliseconds;
            using var skiaGpuFillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            using var skiaGpuStrokePaint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                Color = new SKColor(0x1f, 0x29, 0x37),
                StrokeWidth = RenderScale,
            };

            for (var frame = 0; frame < WarmupFrames; frame++)
            {
                RenderProGpu(compositor, gpu, texture, visual, FrameValues(frame), waitForCompletion: true);
                DrawSkia(skiaSurface.Canvas, skiaFillPaint, skiaStrokePaint, FrameValues(frame));
                skiaSurface.Canvas.Flush();
                DrawSkia(skiaGpu.Canvas, skiaGpuFillPaint, skiaGpuStrokePaint, FrameValues(frame));
                skiaGpu.FlushAndWait();
            }
            _ = texture.ReadPixels();

            var proGpuComplete = Measure(ProGpuCompleteFrames, frame =>
                RenderProGpu(
                    compositor,
                    gpu,
                    texture,
                    visual,
                    FrameValues(frame + WarmupFrames),
                    waitForCompletion: true));

            byte[]? proGpuBytes = null;
            var proGpuReadback = Measure(ProGpuReadbackFrames, frame =>
            {
                RenderProGpu(
                    compositor,
                    gpu,
                    texture,
                    visual,
                    FrameValues(frame + WarmupFrames),
                    waitForCompletion: false);
                proGpuBytes = texture.ReadPixels();
            });

            var skiaDraw = Measure(SkiaDrawFrames, frame =>
            {
                DrawSkia(
                    skiaSurface.Canvas,
                    skiaFillPaint,
                    skiaStrokePaint,
                    FrameValues(frame + WarmupFrames));
                skiaSurface.Canvas.Flush();
            });

            byte[]? skiaBytes = null;
            var skiaDrawAndCopy = Measure(SkiaCopyFrames, frame =>
            {
                DrawSkia(
                    skiaSurface.Canvas,
                    skiaFillPaint,
                    skiaStrokePaint,
                    FrameValues(frame + WarmupFrames));
                skiaSurface.Canvas.Flush();
                skiaBytes = CopySurface(skiaSurface);
            });

            var skiaGpuDraw = Measure(SkiaGpuFrames, frame =>
            {
                DrawSkia(
                    skiaGpu.Canvas,
                    skiaGpuFillPaint,
                    skiaGpuStrokePaint,
                    FrameValues(frame + WarmupFrames));
                skiaGpu.FlushAndWait();
            });

            var finalValues = FrameValues(100);
            RenderProGpu(
                compositor,
                gpu,
                texture,
                visual,
                finalValues,
                waitForCompletion: false);
            proGpuBytes = texture.ReadPixels();
            DrawSkia(skiaSurface.Canvas, skiaFillPaint, skiaStrokePaint, finalValues);
            skiaSurface.Canvas.Flush();
            skiaBytes = CopySurface(skiaSurface);
            DrawSkia(skiaGpu.Canvas, skiaGpuFillPaint, skiaGpuStrokePaint, finalValues);
            skiaGpu.FlushAndWait();
            var skiaGpuBytes = skiaGpu.ReadPixels();

            ValidateBuffer(proGpuBytes, "ProGPU");
            ValidateBuffer(skiaBytes, "SkiaSharp");
            ValidateBuffer(skiaGpuBytes, "SkiaSharp GPU");
            var difference = Compare(proGpuBytes, skiaBytes);
            var gpuDifference = Compare(proGpuBytes, skiaGpuBytes);
            var proGpuPath = Path.Combine(outputDirectory, "progpu-bar.png");
            var skiaPath = Path.Combine(outputDirectory, "skiasharp-bar.png");
            var skiaGpuPath = Path.Combine(outputDirectory, "skiasharp-gpu-bar.png");
            var sideBySidePath = Path.Combine(outputDirectory, "side-by-side.png");
            var gpuSideBySidePath = Path.Combine(outputDirectory, "gpu-side-by-side.png");
            SaveRgba(proGpuBytes, skiaInfo, proGpuPath);
            SaveRgba(skiaBytes, skiaInfo, skiaPath);
            SaveRgba(skiaGpuBytes, skiaInfo, skiaGpuPath);
            SaveSideBySide(proGpuBytes, skiaBytes, skiaInfo, sideBySidePath);
            SaveSideBySide(proGpuBytes, skiaGpuBytes, skiaInfo, gpuSideBySidePath);

            Console.WriteLine("Workload: 587x373 RGBA8, 6 changing bars, reused renderer/surface/texture");
            Console.WriteLine("ProGPU: 0.1.0-preview.12, WebGPU, net10.0");
            Console.WriteLine("SkiaSharp: 4.151.1, CPU raster, net10.0");
            Console.WriteLine(
                $"SkiaSharp GPU: 4.151.1, Direct3D 12, renderer={skiaGpu.Renderer}, net10.0");
            Console.WriteLine($"ProGPU cold WgpuContext.Initialize: {gpuInitMs:F3} ms");
            Console.WriteLine($"SkiaSharp GPU cold context+surface init: {skiaGpuInitMs:F3} ms");
            Console.WriteLine($"ProGPU render+WaitIdle frames={ProGpuCompleteFrames}: {proGpuComplete}");
            Console.WriteLine($"ProGPU render+RGBA-readback frames={ProGpuReadbackFrames}: {proGpuReadback}");
            Console.WriteLine($"SkiaSharp draw frames={SkiaDrawFrames}: {skiaDraw}");
            Console.WriteLine($"SkiaSharp draw+managed-copy frames={SkiaCopyFrames}: {skiaDrawAndCopy}");
            Console.WriteLine($"SkiaSharp GPU draw+Flush(sync) frames={SkiaGpuFrames}: {skiaGpuDraw}");
            Console.WriteLine(
                $"Ratio ProGPU/SkiaSharp: completed-render=" +
                $"{proGpuComplete.AverageMs / skiaDraw.AverageMs:F2}x, " +
                $"CPU-readable-RGBA={proGpuReadback.AverageMs / skiaDrawAndCopy.AverageMs:F2}x");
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

    private static IReadOnlyList<int> FrameValues(int frame) =>
        ValueFrames[frame % ValueFrames.Length];

    private static int[] Values(int frame) => Enumerable.Range(0, 6)
        .Select(index => 20 + ((frame * 13 + index * 17) % 90))
        .ToArray();

    private static void RenderProGpu(
        Compositor compositor,
        WgpuContext gpu,
        GpuTexture texture,
        BarGraphVisual visual,
        IReadOnlyList<int> values,
        bool waitForCompletion)
    {
        visual.SetValues(values);
        compositor.RenderOffscreen(
            visual,
            Width,
            Height,
            texture,
            padding: 0,
            dpiScale: 1,
            clearColor: Vector4.One);
        if (waitForCompletion)
        {
            gpu.WaitIdle();
        }
    }

    private static void DrawSkia(
        SKCanvas canvas,
        SKPaint fillPaint,
        SKPaint strokePaint,
        IReadOnlyList<int> values)
    {
        canvas.Clear(SKColors.White);
        var margin = 20.0f * RenderScale;
        var bottom = margin + values.Max() * 2.0f * RenderScale;
        for (var index = 0; index < values.Count; index++)
        {
            var left = margin + index * 62.0f * RenderScale;
            var right = left + 44.0f * RenderScale;
            var top = bottom - values[index] * 2.0f * RenderScale;
            var rect = new SKRect(left, top, right, bottom);
            fillPaint.Color = SkiaColors[index % SkiaColors.Length];
            canvas.DrawRect(rect, fillPaint);
            canvas.DrawRect(rect, strokePaint);
        }
    }

    private static byte[] CopySurface(SKSurface surface)
    {
        using var pixmap = surface.PeekPixels()
            ?? throw new InvalidOperationException("SkiaSharp could not expose surface pixels.");
        var bytes = new byte[ByteCount];
        Marshal.Copy(pixmap.GetPixels(), bytes, 0, bytes.Length);
        return bytes;
    }

    private static void ValidateBuffer(byte[] bytes, string renderer)
    {
        if (bytes.Length != ByteCount)
        {
            throw new InvalidOperationException(
                $"{renderer} returned {bytes.Length} bytes; expected {ByteCount}.");
        }
        if (bytes.All(value => value == bytes[0]))
        {
            throw new InvalidOperationException($"{renderer} returned a uniform image.");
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
            ?? throw new InvalidOperationException("SkiaSharp could not create the comparison image.");
        combined.Canvas.Clear(SKColors.Black);
        combined.Canvas.DrawBitmap(leftBitmap, 0, 0, new SKSamplingOptions(), null);
        combined.Canvas.DrawBitmap(rightBitmap, info.Width + 8, 0, new SKSamplingOptions(), null);
        combined.Canvas.Flush();
        using var image = combined.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }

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
}

internal sealed class BarGraphVisual : Visual
{
    private const int Width = 587;
    private const int Height = 373;
    private const float RenderScale = 96.0f / 72.0f;

    private static readonly SolidColorBrush[] FillBrushes =
    [
        new(0x2563ebff),
        new(0x16a34aff),
        new(0xea580cff),
        new(0x9333eaff),
    ];

    private static readonly Pen BorderPen = new(new SolidColorBrush(0x1f2937ff), RenderScale);
    private readonly int[] _values = new int[6];

    public BarGraphVisual()
    {
        Size = new Vector2(Width, Height);
    }

    public void SetValues(IReadOnlyList<int> values)
    {
        if (values.Count != _values.Length)
        {
            throw new ArgumentException("Exactly six values are required.", nameof(values));
        }
        for (var index = 0; index < _values.Length; index++)
        {
            _values[index] = values[index];
        }
        Invalidate();
    }

    public override void OnRender(DrawingContext context)
    {
        var margin = 20.0f * RenderScale;
        var bottom = margin + _values.Max() * 2.0f * RenderScale;
        for (var index = 0; index < _values.Length; index++)
        {
            var left = margin + index * 62.0f * RenderScale;
            var top = bottom - _values[index] * 2.0f * RenderScale;
            context.DrawRectangle(
                FillBrushes[index % FillBrushes.Length],
                BorderPen,
                new Rect(left, top, 44.0f * RenderScale, _values[index] * 2.0f * RenderScale));
        }
    }
}
