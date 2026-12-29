using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace League.Services;

/// <summary>
/// Direct ONNX Runtime PP-OCRv5 Mobile engine for horizontal LoL game chat screenshots.
/// Adapted from RiftLens (MIT License, Copyright (c) 2026 Nixz): uses horizontal-only DBNet box extraction,
/// reusable tensor/pixel buffers, CTC confidence filtering, and a bounded line-crop hash cache.
/// </summary>
public sealed class PaddleOcrTextRecognizer : ITextRecognizer, IDisposable
{
    private const string DetFileName = "ch_PP-OCRv5_mobile_det.onnx";
    private const string RecFileName = "ch_PP-OCRv5_rec_mobile.onnx";
    private const string DictFileName = "ppocrv5_dict.txt";

    private const float DetectionPixelThreshold = 0.30f;
    private const float DetectionBoxThreshold = 0.55f;
    private const int DetectionLongSide = 960;
    private const int RecognitionHeight = 48;
    private const int RecognitionMaxWidth = 1600;
    private const int MaxLineCacheEntries = 64;

    private static readonly float[] DetLutB = BuildDetLut(0.485f, 0.229f);
    private static readonly float[] DetLutG = BuildDetLut(0.456f, 0.224f);
    private static readonly float[] DetLutR = BuildDetLut(0.406f, 0.225f);
    private static readonly float[] RecLut = BuildRecLut();

    private readonly InferenceSession _detector;
    private readonly InferenceSession _recognizer;
    private readonly string _detectorInput;
    private readonly string _recognizerInput;
    private readonly string[] _dictionary;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Dictionary<LineCropKey, CachedLineResult> _lineCache = [];
    private readonly Queue<LineCropKey> _lineCacheOrder = new();
    private readonly byte[] _recScratchBgr = new byte[RecognitionMaxWidth * 3 * RecognitionHeight];

    private float[] _detectionValues = [];
    private float[] _recognitionValues = [];
    private byte[] _detectionMask = [];
    private int[] _componentQueue = [];
    private byte[] _frameBgr = [];
    private byte[] _rawRowScratch = [];
    private bool _disposed;

    private PaddleOcrTextRecognizer(InferenceSession detector, InferenceSession recognizer, string[] dictionary)
    {
        _detector = detector;
        _recognizer = recognizer;
        _detectorInput = detector.InputMetadata.Keys.Single();
        _recognizerInput = recognizer.InputMetadata.Keys.Single();
        _dictionary = dictionary;
    }

    public static PaddleOcrTextRecognizer? TryCreate()
    {
        if (!TryResolveModelPaths(out string det, out string rec, out string dict))
        {
            return null;
        }

        return TryCreate(det, rec, dict);
    }

    public static PaddleOcrTextRecognizer? TryCreate(string detPath, string recPath, string dictPath)
    {
        if (!File.Exists(detPath) || !File.Exists(recPath) || !File.Exists(dictPath))
        {
            return null;
        }

        InferenceSession? detector = null;
        InferenceSession? recognizer = null;
        try
        {
            using SessionOptions options = CreateSessionOptions();
            detector = new InferenceSession(detPath, options);
            recognizer = new InferenceSession(recPath, options);
            string[] dictionary = File.ReadAllLines(dictPath, Encoding.UTF8);
            if (dictionary.Length == 0)
            {
                detector.Dispose();
                recognizer.Dispose();
                return null;
            }

            AppLog.Shared.Info(LogCategory.Data, "已加载本地 PP-OCRv5 ONNX 中文识别引擎");
            return new PaddleOcrTextRecognizer(detector, recognizer, dictionary);
        }
        catch (Exception ex)
        {
            detector?.Dispose();
            recognizer?.Dispose();
            AppLog.Shared.Warn(LogCategory.Data, "初始化本地 PP-OCRv5 ONNX 引擎失败，将回退系统 OCR", ex);
            return null;
        }
    }

    public async Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token)
    {
        if (_disposed || image.Width <= 0 || image.Height <= 0)
        {
            return [];
        }

        await _gate.WaitAsync(token);
        try
        {
            if (_disposed)
            {
                return [];
            }

            return await Task.Run(() => RecognizeCore(image, token), token);
        }
        finally
        {
            _gate.Release();
        }
    }

    public static bool IsPlausibleChatText(string text, float confidence)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (confidence < 0.45f)
        {
            return false;
        }

        bool hasCjk = trimmed.Any(IsCjkChar);
        if (!hasCjk && trimmed.Length <= 4 && confidence < 0.72f)
        {
            return false;
        }

        int readable = 0;
        int total = 0;
        foreach (char ch in trimmed)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            total++;
            if (IsReadableChatChar(ch))
            {
                readable++;
            }
        }

        if (total == 0 || (double)readable / total < 0.45)
        {
            return false;
        }

        if (!hasCjk && trimmed.Length >= 5 && trimmed.All(ch => ch is >= 'A' and <= 'Z') && confidence < 0.85f)
        {
            return false;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Wait();
        try
        {
            _detector.Dispose();
            _recognizer.Dispose();
            _lineCache.Clear();
            _lineCacheOrder.Clear();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private IReadOnlyList<RecognizedLine> RecognizeCore(Bitmap bitmap, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        (byte[] frameBgr, int frameStride) = ReadFrameBgr(bitmap);
        List<Rectangle> lines = DetectLines(bitmap, token);
        if (lines.Count == 0)
        {
            return [];
        }

        var result = new List<RecognizedLine>(lines.Count);
        foreach (Rectangle line in lines)
        {
            token.ThrowIfCancellationRequested();
            LineCropKey key = ComputeCropKey(frameBgr, frameStride, line);
            if (_lineCache.TryGetValue(key, out CachedLineResult cached))
            {
                if (!string.IsNullOrEmpty(cached.Text))
                {
                    result.Add(new RecognizedLine(cached.Text, line));
                }

                continue;
            }

            (string text, float confidence) = RecognizeLine(bitmap, line);
            string accepted = IsPlausibleChatText(text, confidence) ? text.Trim() : string.Empty;
            CacheLineResult(key, new CachedLineResult(accepted, confidence));
            if (!string.IsNullOrEmpty(accepted))
            {
                result.Add(new RecognizedLine(accepted, line));
            }
        }

        return result;
    }

    private List<Rectangle> DetectLines(Bitmap source, CancellationToken token)
    {
        int srcWidth = source.Width;
        int srcHeight = source.Height;
        double scale = DetectionLongSide / (double)Math.Max(srcWidth, srcHeight);
        int inputWidth = Math.Max(32, RoundToNearest(srcWidth * scale, 32));
        int inputHeight = Math.Max(32, RoundToNearest(srcHeight * scale, 32));

        DenseTensor<float> tensor = CreateDetectionTensor(source, inputWidth, inputHeight);
        token.ThrowIfCancellationRequested();
        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = _detector.Run([
            NamedOnnxValue.CreateFromTensor(_detectorInput, tensor),
        ]);

        Tensor<float> map = outputs[0].AsTensor<float>();
        if (map.Dimensions.Length != 4 || map.Dimensions[0] < 1 || map.Dimensions[1] < 1)
        {
            return [];
        }

        int outH = map.Dimensions[2];
        int outW = map.Dimensions[3];
        ReadOnlySpan<float> probs = map is DenseTensor<float> dense ? dense.Buffer.Span : map.ToArray();
        List<DetectionComponent> components = FindComponents(probs, outW, outH);

        double ratioX = srcWidth / (double)outW;
        double ratioY = srcHeight / (double)outH;
        var boxes = new List<Rectangle>(components.Count);
        foreach (DetectionComponent comp in components)
        {
            int compH = comp.Bottom - comp.Top + 1;
            int expandX = Math.Max(3, (int)Math.Round(compH * 0.55));
            int expandY = Math.Max(2, (int)Math.Round(compH * 0.35));
            int left = Math.Clamp((int)Math.Floor((comp.Left - expandX) * ratioX), 0, srcWidth - 1);
            int top = Math.Clamp((int)Math.Floor((comp.Top - expandY) * ratioY), 0, srcHeight - 1);
            int right = Math.Clamp((int)Math.Ceiling((comp.Right + 1 + expandX) * ratioX), left + 1, srcWidth);
            int bottom = Math.Clamp((int)Math.Ceiling((comp.Bottom + 1 + expandY) * ratioY), top + 1, srcHeight);
            Rectangle box = Rectangle.FromLTRB(left, top, right, bottom);
            if (box.Width >= 6 && box.Height >= 6)
            {
                boxes.Add(box);
            }
        }

        return MergeLineBoxes(boxes);
    }

    private List<DetectionComponent> FindComponents(ReadOnlySpan<float> probs, int width, int height)
    {
        int pixelCount = width * height;
        if (_detectionMask.Length < pixelCount)
        {
            _detectionMask = new byte[pixelCount];
        }

        if (_componentQueue.Length < pixelCount)
        {
            _componentQueue = new int[pixelCount];
        }

        for (int i = 0; i < pixelCount; i++)
        {
            _detectionMask[i] = probs[i] >= DetectionPixelThreshold ? (byte)1 : (byte)0;
        }

        var result = new List<DetectionComponent>();
        for (int start = 0; start < pixelCount; start++)
        {
            if (_detectionMask[start] == 0)
            {
                continue;
            }

            if (TryFloodComponent(probs, width, height, start, out DetectionComponent comp))
            {
                result.Add(comp);
            }
        }

        return result;
    }

    private bool TryFloodComponent(
        ReadOnlySpan<float> probs,
        int width,
        int height,
        int start,
        out DetectionComponent component
    )
    {
        int head = 0;
        int tail = 0;
        _componentQueue[tail++] = start;
        _detectionMask[start] = 0;

        int left = start % width;
        int right = left;
        int top = start / width;
        int bottom = top;
        float score = 0f;
        int count = 0;

        while (head < tail)
        {
            int idx = _componentQueue[head++];
            int x = idx % width;
            int y = idx / width;
            if (x < left)
            {
                left = x;
            }

            if (x > right)
            {
                right = x;
            }

            if (y < top)
            {
                top = y;
            }

            if (y > bottom)
            {
                bottom = y;
            }

            score += probs[idx];
            count++;

            EnqueueIfActive(x > 0 ? idx - 1 : -1, ref tail);
            EnqueueIfActive(x + 1 < width ? idx + 1 : -1, ref tail);
            EnqueueIfActive(y > 0 ? idx - width : -1, ref tail);
            EnqueueIfActive(y + 1 < height ? idx + width : -1, ref tail);
        }

        component = new DetectionComponent(left, top, right, bottom);
        return (right - left + 1) >= 4
            && (bottom - top + 1) >= 3
            && count >= 12
            && (score / count) >= DetectionBoxThreshold;
    }

    private void EnqueueIfActive(int index, ref int tail)
    {
        if (index >= 0 && _detectionMask[index] != 0)
        {
            _detectionMask[index] = 0;
            _componentQueue[tail++] = index;
        }
    }

    private static List<Rectangle> MergeLineBoxes(List<Rectangle> boxes)
    {
        boxes.Sort(
            static (a, b) =>
            {
                int topCmp = a.Top.CompareTo(b.Top);
                return topCmp != 0 ? topCmp : a.Left.CompareTo(b.Left);
            }
        );

        var merged = new List<Rectangle>(boxes.Count);
        foreach (Rectangle box in boxes)
        {
            int matchIdx = -1;
            for (int i = 0; i < merged.Count; i++)
            {
                Rectangle cand = merged[i];
                int overlap = Math.Min(cand.Bottom, box.Bottom) - Math.Max(cand.Top, box.Top);
                int minH = Math.Min(cand.Height, box.Height);
                double centerDist = Math.Abs((cand.Top + cand.Bottom) / 2.0 - (box.Top + box.Bottom) / 2.0);
                int gapX = Math.Max(0, Math.Max(cand.Left, box.Left) - Math.Min(cand.Right, box.Right));
                if (
                    (overlap >= minH * 0.42 || centerDist <= minH * 0.45)
                    && gapX <= Math.Max(cand.Height, box.Height) * 8
                )
                {
                    matchIdx = i;
                    break;
                }
            }

            if (matchIdx < 0)
            {
                merged.Add(box);
            }
            else
            {
                merged[matchIdx] = Rectangle.Union(merged[matchIdx], box);
            }
        }

        merged.Sort(
            static (a, b) =>
            {
                int topCmp = a.Top.CompareTo(b.Top);
                return topCmp != 0 ? topCmp : a.Left.CompareTo(b.Left);
            }
        );
        return merged;
    }

    private (string Text, float Confidence) RecognizeLine(Bitmap source, Rectangle region)
    {
        double ratio = region.Width / (double)Math.Max(1, region.Height);
        int width = Math.Clamp(RoundUp((int)Math.Ceiling(ratio * RecognitionHeight), 4), 32, RecognitionMaxWidth);
        int totalElements = 3 * RecognitionHeight * width;
        if (_recognitionValues.Length < totalElements)
        {
            _recognitionValues = new float[totalElements];
        }

        FillRecognitionTensor(source, region, width);
        var tensor = new DenseTensor<float>(
            _recognitionValues.AsMemory(0, totalElements),
            [1, 3, RecognitionHeight, width]
        );

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = _recognizer.Run([
            NamedOnnxValue.CreateFromTensor(_recognizerInput, tensor),
        ]);
        Tensor<float> output = outputs[0].AsTensor<float>();
        if (output.Dimensions.Length != 3 || output.Dimensions[0] < 1)
        {
            return (string.Empty, 0f);
        }

        int timeSteps = output.Dimensions[1];
        int classes = output.Dimensions[2];
        ReadOnlySpan<float> values = output is DenseTensor<float> dense ? dense.Buffer.Span : output.ToArray();
        return DecodeCtc(values, timeSteps, classes);
    }

    private (string Text, float Confidence) DecodeCtc(ReadOnlySpan<float> values, int timeSteps, int classes)
    {
        var sb = new StringBuilder(Math.Min(timeSteps, 64));
        float confidence = 0f;
        int accepted = 0;
        int previous = -1;

        for (int t = 0; t < timeSteps; t++)
        {
            int offset = t * classes;
            int bestIdx = 0;
            float bestScore = values[offset];
            for (int c = 1; c < classes; c++)
            {
                float score = values[offset + c];
                if (score > bestScore)
                {
                    bestIdx = c;
                    bestScore = score;
                }
            }

            if (bestIdx != 0 && bestIdx != previous && bestIdx - 1 < _dictionary.Length)
            {
                sb.Append(_dictionary[bestIdx - 1]);
                confidence += bestScore;
                accepted++;
            }

            previous = bestIdx;
        }

        return (sb.ToString().Normalize(NormalizationForm.FormC), accepted == 0 ? 0f : confidence / accepted);
    }

    private DenseTensor<float> CreateDetectionTensor(Bitmap source, int dstWidth, int dstHeight)
    {
        int plane = dstWidth * dstHeight;
        if (_detectionValues.Length < plane * 3)
        {
            _detectionValues = new float[plane * 3];
        }

        using var resized = new Bitmap(dstWidth, dstHeight, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(resized))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(
                source,
                new Rectangle(0, 0, dstWidth, dstHeight),
                0,
                0,
                source.Width,
                source.Height,
                GraphicsUnit.Pixel
            );
        }

        BitmapData data = resized.LockBits(
            new Rectangle(0, 0, dstWidth, dstHeight),
            ImageLockMode.ReadOnly,
            PixelFormat.Format24bppRgb
        );
        try
        {
            int stride = Math.Abs(data.Stride);
            int rowBytes = dstWidth * 3;
            if (_rawRowScratch.Length < rowBytes)
            {
                _rawRowScratch = new byte[rowBytes];
            }

            for (int y = 0; y < dstHeight; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * stride), _rawRowScratch, 0, rowBytes);
                int dstRow = y * dstWidth;
                for (int x = 0; x < dstWidth; x++)
                {
                    int off = x * 3;
                    int idx = dstRow + x;
                    _detectionValues[idx] = DetLutB[_rawRowScratch[off]];
                    _detectionValues[plane + idx] = DetLutG[_rawRowScratch[off + 1]];
                    _detectionValues[plane * 2 + idx] = DetLutR[_rawRowScratch[off + 2]];
                }
            }
        }
        finally
        {
            resized.UnlockBits(data);
        }

        return new DenseTensor<float>(_detectionValues.AsMemory(0, plane * 3), [1, 3, dstHeight, dstWidth]);
    }

    private void FillRecognitionTensor(Bitmap source, Rectangle region, int targetWidth)
    {
        using Bitmap segment = source.Clone(region, PixelFormat.Format24bppRgb);
        using var resized = new Bitmap(targetWidth, RecognitionHeight, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(resized))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(
                segment,
                new Rectangle(0, 0, targetWidth, RecognitionHeight),
                0,
                0,
                segment.Width,
                segment.Height,
                GraphicsUnit.Pixel
            );
        }

        BitmapData data = resized.LockBits(
            new Rectangle(0, 0, targetWidth, RecognitionHeight),
            ImageLockMode.ReadOnly,
            PixelFormat.Format24bppRgb
        );
        try
        {
            int stride = Math.Abs(data.Stride);
            int rowBytes = targetWidth * 3;
            int plane = RecognitionHeight * targetWidth;
            for (int y = 0; y < RecognitionHeight; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * stride), _recScratchBgr, 0, rowBytes);
                int dstRow = y * targetWidth;
                for (int x = 0; x < targetWidth; x++)
                {
                    int off = x * 3;
                    int idx = dstRow + x;
                    _recognitionValues[idx] = RecLut[_recScratchBgr[off]];
                    _recognitionValues[plane + idx] = RecLut[_recScratchBgr[off + 1]];
                    _recognitionValues[plane * 2 + idx] = RecLut[_recScratchBgr[off + 2]];
                }
            }
        }
        finally
        {
            resized.UnlockBits(data);
        }
    }

    private (byte[] Pixels, int Stride) ReadFrameBgr(Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        int dstStride = width * 3;
        int required = dstStride * height;
        if (_frameBgr.Length < required)
        {
            _frameBgr = new byte[required];
        }

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb
        );
        try
        {
            int srcRowBytes = width * 4;
            if (_rawRowScratch.Length < srcRowBytes)
            {
                _rawRowScratch = new byte[srcRowBytes];
            }

            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), _rawRowScratch, 0, srcRowBytes);
                int dst = y * dstStride;
                for (int x = 0; x < width; x++)
                {
                    int src = x * 4;
                    _frameBgr[dst++] = _rawRowScratch[src];
                    _frameBgr[dst++] = _rawRowScratch[src + 1];
                    _frameBgr[dst++] = _rawRowScratch[src + 2];
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return (_frameBgr, dstStride);
    }

    private void CacheLineResult(LineCropKey key, CachedLineResult entry)
    {
        if (_lineCache.ContainsKey(key))
        {
            _lineCache[key] = entry;
            return;
        }

        if (_lineCacheOrder.Count >= MaxLineCacheEntries)
        {
            LineCropKey oldest = _lineCacheOrder.Dequeue();
            _lineCache.Remove(oldest);
        }

        _lineCache[key] = entry;
        _lineCacheOrder.Enqueue(key);
    }

    private static LineCropKey ComputeCropKey(byte[] frameBgr, int frameStride, Rectangle line)
    {
        const ulong fnvOffset = 14695981039346656037UL;
        const ulong fnvPrime = 1099511628211UL;
        ulong hash = fnvOffset;
        int stepY = Math.Max(1, line.Height / 10);
        int stepX = Math.Max(1, line.Width / 48);

        for (int y = line.Top; y < line.Bottom; y += stepY)
        {
            int row = y * frameStride;
            for (int x = line.Left; x < line.Right; x += stepX)
            {
                int off = row + x * 3;
                hash = (hash ^ (uint)(frameBgr[off] >> 3)) * fnvPrime;
                hash = (hash ^ (uint)(frameBgr[off + 1] >> 3)) * fnvPrime;
                hash = (hash ^ (uint)(frameBgr[off + 2] >> 3)) * fnvPrime;
            }
        }

        return new LineCropKey(line.Width, line.Height, hash);
    }

    private static SessionOptions CreateSessionOptions()
    {
        int threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        return new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = threads,
            InterOpNumThreads = 1,
        };
    }

    private static bool TryResolveModelPaths(out string det, out string rec, out string dict)
    {
        string baseDir = AppContext.BaseDirectory;
        string localOcr = Path.Combine(baseDir, "OcrModels", "PP-OCRv5");
        string userOcr = Path.Combine(AppDataPaths.LocalData, "LeagueHistory", "OcrModels", "PP-OCRv5");
        string legacyV5 = Path.Combine(baseDir, "models", "v5");

        det = FirstExisting(
            Path.Combine(localOcr, DetFileName),
            Path.Combine(userOcr, DetFileName),
            Path.Combine(legacyV5, DetFileName)
        );
        rec = FirstExisting(Path.Combine(localOcr, RecFileName), Path.Combine(userOcr, RecFileName));
        dict = FirstExisting(Path.Combine(localOcr, DictFileName), Path.Combine(userOcr, DictFileName));

        return !string.IsNullOrEmpty(det) && !string.IsNullOrEmpty(rec) && !string.IsNullOrEmpty(dict);
    }

    private static string FirstExisting(params string[] candidates)
    {
        foreach (string path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return string.Empty;
    }

    private static float[] BuildDetLut(float mean, float std)
    {
        float[] lut = new float[256];
        for (int i = 0; i < 256; i++)
        {
            lut[i] = ((i / 255f) - mean) / std;
        }

        return lut;
    }

    private static float[] BuildRecLut()
    {
        float[] lut = new float[256];
        for (int i = 0; i < 256; i++)
        {
            lut[i] = ((i / 255f) - 0.5f) / 0.5f;
        }

        return lut;
    }

    private static int RoundToNearest(double value, int multiple) =>
        Math.Max(multiple, (int)Math.Round(value / multiple) * multiple);

    private static int RoundUp(int value, int multiple) => ((value + multiple - 1) / multiple) * multiple;

    private static bool IsCjkChar(char ch) => ch is >= '\u4E00' and <= '\u9FFF';

    private static bool IsReadableChatChar(char ch) =>
        char.IsLetterOrDigit(ch)
        || IsCjkChar(ch)
        || ch is >= '\u3000' and <= '\u303F'
        || ch is >= '\uFF00' and <= '\uFFEF'
        || ch is ':' or '：' or '[' or ']' or '(' or ')' or '!' or '?' or '？' or '/' or '-' or '*' or '%' or '.';

    private readonly record struct DetectionComponent(int Left, int Top, int Right, int Bottom);

    private readonly record struct LineCropKey(int Width, int Height, ulong Hash);

    private readonly record struct CachedLineResult(string Text, float Confidence);
}
