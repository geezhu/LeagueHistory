using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace League.Services;

/// <summary>
/// Captures the in-game left chat history by holding Z, hovering the chat box, scrolling top-to-bottom, and running
/// offline OCR with overlap deduplication.
/// </summary>
public sealed class InGameChatHistoryScanner
{
    private const double ReferenceHeight = 1080.0;

    // Expanded Z-key chat history region at 1080p, anchored to the left edge.
    private static readonly RectangleF ReferenceExpandedChat = new(16, 220, 684, 625);

    // Safe point inside the chat box at 1080p so wheel events scroll chat instead of zooming the camera.
    private static readonly PointF ReferenceHoverPoint = new(240, 660);

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint KeyEventFScanCode = 0x0008;
    private const uint MouseEventFWheel = 0x0800;
    private const ushort ScanKeyZ = 0x2C;
    private const int WheelDelta = 120;
    private const int ScrollToTopSteps = 12;
    private const int MaxPages = 14;
    private const int ScrollNotchesPerPage = 4;

    private readonly ITextRecognizer _recognizer;

    public InGameChatHistoryScanner(ITextRecognizer recognizer)
    {
        _recognizer = recognizer ?? throw new ArgumentNullException(nameof(recognizer));
    }

    public static string DebugCapturesRoot =>
        Path.Combine(AppDataPaths.LocalData, "League", "DebugCaptures", "ChatHistory");

    public async Task<(IReadOnlyList<string> Lines, string? Error)> ScanAsync(
        IntPtr gameWindow,
        Action<string>? progress = null,
        bool saveDebugCaptures = false,
        CancellationToken token = default
    )
    {
        if (gameWindow == IntPtr.Zero)
        {
            return ([], "未找到运行中的游戏窗口。");
        }

        if (!GameInputService.HasInputPermission())
        {
            return ([], "请以管理员身份运行程序，才能模拟按住 Z 与滚轮翻页。");
        }

        if (!ClientWindowTracker.TryGetClientArea(gameWindow, out Rectangle gameBounds) || gameBounds.Width < 200)
        {
            return ([], "无法读取游戏窗口区域。");
        }

        if (!GameInputService.GetGameForegroundState().IsGame)
        {
            SetForegroundWindow(gameWindow);
            await Task.Delay(120, token);
            if (!GameInputService.GetGameForegroundState().IsGame)
            {
                return ([], "请保持游戏窗口在前台后再提取聊天。");
            }
        }

        progress?.Invoke("正在按住 Z 翻页截取聊天记录…");
        List<Bitmap> crops = await CaptureScrolledCropsAsync(gameWindow, gameBounds, token);
        if (crops.Count == 0)
        {
            return ([], "未能截取到游戏聊天画面。");
        }

        try
        {
            progress?.Invoke($"已截取 {crops.Count} 页，正在离线识别文字…");
            IReadOnlyList<string> merged = await RecognizePagesAsync(crops, gameBounds, saveDebugCaptures, token);
            return (merged, null);
        }
        finally
        {
            foreach (Bitmap crop in crops)
            {
                crop.Dispose();
            }
        }
    }

    private async Task<IReadOnlyList<string>> RecognizePagesAsync(
        IReadOnlyList<Bitmap> crops,
        Rectangle gameBounds,
        bool saveDebugCaptures,
        CancellationToken token
    )
    {
        string? debugDir = saveDebugCaptures ? CreateDebugSessionDirectory() : null;
        var debugLog = debugDir != null ? new System.Text.StringBuilder() : null;
        bool useCloudVlm = _recognizer is VisionLlmTextRecognizer;
        bool useNativeColor = _recognizer is PaddleOcrTextRecognizer;
        string engineName = useCloudVlm ? "CloudVLM" : (useNativeColor ? "PP-OCRv5" : "WindowsOCR");
        debugLog?.AppendLine($"Engine: {engineName}");
        debugLog?.AppendLine($"GameBounds: {gameBounds.Left},{gameBounds.Top},{gameBounds.Width}x{gameBounds.Height}");
        debugLog?.AppendLine($"CapturedPages: {crops.Count}");

        var pages = new List<IReadOnlyList<string>>(crops.Count);
        Rectangle? sharedBox = crops.Count > 0 ? DetectChatBoxBounds(crops[0]) : null;
        for (int i = 0; i < crops.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            using Bitmap prepared = useCloudVlm
                ? PrepareRawColorCrop(crops[i], sharedBox)
                : (useNativeColor ? PrepareColorForOcr(crops[i], sharedBox) : PrepareForOcr(crops[i]));
            if (debugDir != null)
            {
                TrySaveBitmap(crops[i], Path.Combine(debugDir, $"page-{i + 1:D2}-raw.png"));
                TrySaveBitmap(prepared, Path.Combine(debugDir, $"page-{i + 1:D2}-ocr.png"));
            }

            IReadOnlyList<RecognizedLine> recognized = await _recognizer.RecognizeAsync(prepared, token);
            string[] pageLines = GroupRecognizedLines(recognized);
            pages.Add(pageLines);

            if (debugLog != null)
            {
                debugLog.AppendLine($"--- Page {i + 1:D2} ({pageLines.Length} lines) ---");
                foreach (string line in pageLines)
                {
                    debugLog.AppendLine(line);
                }
            }
        }

        IReadOnlyList<string> merged = MergePages(pages);
        if (debugDir != null && debugLog != null)
        {
            debugLog.AppendLine($"=== Merged ({merged.Count} lines) ===");
            foreach (string line in merged)
            {
                debugLog.AppendLine(line);
            }

            TryWriteDebugText(Path.Combine(debugDir, "ocr-result.txt"), debugLog.ToString());
        }

        return merged;
    }

    public static bool IsMaskedLine(string? line) =>
        !string.IsNullOrEmpty(line) && line.Contains("**", StringComparison.Ordinal);

    /// <summary>
    /// Groups OCR fragments that share the same visual row (within half a line height) from left to right, then cleans
    /// leading sidebar icon artifacts and drops isolated 1-character icon noise.
    /// </summary>
    public static string[] GroupRecognizedLines(IReadOnlyList<RecognizedLine> recognized)
    {
        if (recognized.Count == 0)
        {
            return [];
        }

        var ordered = recognized
            .Where(line => !string.IsNullOrWhiteSpace(line.Text))
            .OrderBy(line => line.Bounds.Top + line.Bounds.Height / 2)
            .ThenBy(line => line.Bounds.Left)
            .ToList();

        var rows = new List<List<RecognizedLine>>();
        foreach (RecognizedLine item in ordered)
        {
            int centerY = item.Bounds.Top + item.Bounds.Height / 2;
            List<RecognizedLine>? targetRow = null;
            foreach (List<RecognizedLine> row in rows)
            {
                RecognizedLine anchor = row[0];
                int anchorY = anchor.Bounds.Top + anchor.Bounds.Height / 2;
                int tolerance = Math.Max(10, Math.Max(anchor.Bounds.Height, item.Bounds.Height) / 2);
                if (Math.Abs(centerY - anchorY) <= tolerance)
                {
                    targetRow = row;
                    break;
                }
            }

            if (targetRow != null)
            {
                targetRow.Add(item);
            }
            else
            {
                rows.Add([item]);
            }
        }

        var result = new List<string>(rows.Count);
        foreach (List<RecognizedLine> row in rows)
        {
            row.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            string joined = string.Concat(row.Select(part => part.Text.Trim()));
            string cleaned = CleanRecognizedLine(joined);
            if (cleaned.Length >= 2)
            {
                result.Add(cleaned);
            }
        }

        return result.ToArray();
    }

    public static string CleanRecognizedLine(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string text = raw.Trim();
        // Strip leading icon glyphs (e.g. practice tool sidebar icons) immediately before chat channel tags.
        foreach (string tag in new[] { "[队伍]", "[所有人]", "[Team]", "[All]" })
        {
            int idx = text.IndexOf(tag, StringComparison.Ordinal);
            if (idx is > 0 and <= 4)
            {
                text = text[idx..];
                break;
            }
        }

        // Normalize common OCR bracket misreads around champion names.
        text = text.Replace('〈', '（').Replace('〉', '）');
        return text.Trim();
    }

    /// <summary>
    /// Merges consecutively scrolled OCR pages by aligning fuzzy overlapping suffix/prefix runs.
    /// </summary>
    public static IReadOnlyList<string> MergePages(IReadOnlyList<IReadOnlyList<string>> pages)
    {
        var merged = new List<string>();
        foreach (IReadOnlyList<string> page in pages)
        {
            var cleaned = page.Select(line => line.Trim()).Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
            if (cleaned.Count == 0)
            {
                continue;
            }

            if (merged.Count == 0)
            {
                merged.AddRange(cleaned);
                continue;
            }

            int overlap = FindOverlapLength(merged, cleaned);
            for (int i = overlap; i < cleaned.Count; i++)
            {
                merged.Add(cleaned[i]);
            }
        }

        return merged;
    }

    public static bool LinesFuzzyEqual(string a, string b)
    {
        string normA = NormalizeForComparison(a);
        string normB = NormalizeForComparison(b);
        if (normA.Length == 0 || normB.Length == 0)
        {
            return false;
        }

        if (string.Equals(normA, normB, StringComparison.Ordinal))
        {
            return true;
        }

        // When both lines are "sender: body", compare bodies separately so two different messages from the same
        // player (e.g. "不灭狂雷惩戒" vs "不灭狂雷闪现", or "1" vs "2") are never merged by their shared sender prefix.
        if (
            TrySplitSenderAndBody(normA, out string senderA, out string bodyA)
            && TrySplitSenderAndBody(normB, out string senderB, out string bodyB)
        )
        {
            if (!IsSimilar(senderA, senderB, 0.72))
            {
                return false;
            }

            if (string.Equals(bodyA, bodyB, StringComparison.Ordinal))
            {
                return true;
            }

            int bodyMax = Math.Max(bodyA.Length, bodyB.Length);
            if (bodyMax <= 4)
            {
                return false;
            }

            return IsSimilar(bodyA, bodyB, 0.85);
        }

        int maxLen = Math.Max(normA.Length, normB.Length);
        if (maxLen <= 3)
        {
            return false;
        }

        return IsSimilar(normA, normB, 0.72);
    }

    private static bool TrySplitSenderAndBody(string normalized, out string sender, out string body)
    {
        int sep = normalized.LastIndexOfAny([':', '：']);
        if (sep <= 0 || sep >= normalized.Length - 1)
        {
            sender = string.Empty;
            body = string.Empty;
            return false;
        }

        sender = normalized[..sep];
        body = normalized[(sep + 1)..];
        return true;
    }

    private static bool IsSimilar(string a, string b, double threshold)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        int maxLen = Math.Max(a.Length, b.Length);
        if (maxLen == 0)
        {
            return false;
        }

        int distance = LevenshteinDistance(a, b);
        return (1.0 - ((double)distance / maxLen)) >= threshold;
    }

    private static int FindOverlapLength(IReadOnlyList<string> existing, IReadOnlyList<string> next)
    {
        int maxPossible = Math.Min(existing.Count, next.Count);
        for (int len = maxPossible; len >= 1; len--)
        {
            bool seamMatch = LinesFuzzyEqual(existing[^1], next[len - 1]);
            if (len < 4)
            {
                if (!seamMatch)
                {
                    continue;
                }

                bool allMatch = true;
                for (int i = 0; i < len - 1; i++)
                {
                    if (!LinesFuzzyEqual(existing[existing.Count - len + i], next[i]))
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    return len;
                }

                continue;
            }

            bool nearSeamMatch = seamMatch || LinesFuzzyEqual(existing[^2], next[len - 2]);
            if (!nearSeamMatch)
            {
                continue;
            }

            int matched = 0;
            for (int i = 0; i < len; i++)
            {
                if (LinesFuzzyEqual(existing[existing.Count - len + i], next[i]))
                {
                    matched++;
                }
            }

            int required = (int)Math.Ceiling(len * 0.78);
            if (matched >= required)
            {
                return len;
            }
        }

        return 0;
    }

    private static string NormalizeForComparison(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var buffer = new char[text.Length];
        int count = 0;
        foreach (char ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            buffer[count++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer, 0, count);
    }

    private static int LevenshteinDistance(string s, string t)
    {
        int n = s.Length;
        int m = t.Length;
        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (int j = 0; j <= m; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= m; j++)
            {
                int cost = s[i - 1] == t[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }

    private static async Task<List<Bitmap>> CaptureScrolledCropsAsync(
        IntPtr gameWindow,
        Rectangle gameBounds,
        CancellationToken token
    )
    {
        var crops = new List<Bitmap>();
        bool hasSavedCursor = GetCursorPos(out NativePoint savedCursor);
        double scale = gameBounds.Height / ReferenceHeight;
        int hoverX =
            gameBounds.Left + Math.Clamp((int)Math.Round(ReferenceHoverPoint.X * scale), 20, gameBounds.Width - 20);
        int hoverY =
            gameBounds.Top + Math.Clamp((int)Math.Round(ReferenceHoverPoint.Y * scale), 20, gameBounds.Height - 20);

        bool keyHeld = false;
        try
        {
            SetCursorPos(hoverX, hoverY);
            await Task.Delay(30, token);
            SendScanKey(ScanKeyZ, keyUp: false);
            keyHeld = true;
            await Task.Delay(150, token);

            // Scroll to the top of the expanded chat history.
            for (int i = 0; i < ScrollToTopSteps; i++)
            {
                token.ThrowIfCancellationRequested();
                SendMouseWheel(WheelDelta * ScrollNotchesPerPage);
                await Task.Delay(25, token);
            }

            await Task.Delay(100, token);

            for (int page = 0; page < MaxPages; page++)
            {
                token.ThrowIfCancellationRequested();
                if (!GameInputService.GetGameForegroundState().IsGame)
                {
                    break;
                }

                using Bitmap? frame = await GameWindowCapture.CaptureAsync(gameWindow, token);
                if (frame == null)
                {
                    break;
                }

                Bitmap crop = CropChatArea(frame);
                if (crops.Count > 0 && AreBitmapsNearlyIdentical(crops[^1], crop))
                {
                    crop.Dispose();
                    break;
                }

                crops.Add(crop);
                SendMouseWheel(-WheelDelta * ScrollNotchesPerPage);
                await Task.Delay(95, token);
            }

            return crops;
        }
        catch
        {
            foreach (Bitmap crop in crops)
            {
                crop.Dispose();
            }

            throw;
        }
        finally
        {
            if (keyHeld)
            {
                SendScanKey(ScanKeyZ, keyUp: true);
            }

            if (hasSavedCursor)
            {
                SetCursorPos(savedCursor.X, savedCursor.Y);
            }
        }
    }

    private static string? CreateDebugSessionDirectory()
    {
        try
        {
            string dir = Path.Combine(DebugCapturesRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "创建聊天截图调试目录失败", ex);
            return null;
        }
    }

    private static void TrySaveBitmap(Bitmap bitmap, string path)
    {
        try
        {
            bitmap.Save(path, ImageFormat.Png);
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "保存聊天调试截图失败", ex);
        }
    }

    private static void TryWriteDebugText(string path, string content)
    {
        try
        {
            File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "保存聊天调试识别文本失败", ex);
        }
    }

    private static Bitmap CropChatArea(Bitmap frame)
    {
        double scale = frame.Height / ReferenceHeight;
        int x = Math.Clamp((int)Math.Round(ReferenceExpandedChat.X * scale), 0, Math.Max(0, frame.Width - 1));
        int y = Math.Clamp((int)Math.Round(ReferenceExpandedChat.Y * scale), 0, Math.Max(0, frame.Height - 1));
        int w = Math.Clamp((int)Math.Round(ReferenceExpandedChat.Width * scale), 1, frame.Width - x);
        int h = Math.Clamp((int)Math.Round(ReferenceExpandedChat.Height * scale), 1, frame.Height - y);
        return frame.Clone(new Rectangle(x, y, w, h), PixelFormat.Format32bppArgb);
    }

    public static Bitmap PrepareRawColorCrop(Bitmap crop, Rectangle? fixedBox = null)
    {
        Rectangle box = fixedBox.HasValue
            ? Rectangle.Intersect(fixedBox.Value, new Rectangle(0, 0, crop.Width, crop.Height))
            : DetectChatBoxBounds(crop);
        if (box.Width <= 0 || box.Height <= 0)
        {
            box = new Rectangle(0, 0, crop.Width, crop.Height);
        }

        return crop.Clone(box, PixelFormat.Format32bppArgb);
    }

    public static Bitmap PrepareColorForOcr(Bitmap crop, Rectangle? fixedBox = null)
    {
        Rectangle box = fixedBox.HasValue
            ? Rectangle.Intersect(fixedBox.Value, new Rectangle(0, 0, crop.Width, crop.Height))
            : DetectChatBoxBounds(crop);
        if (box.Width <= 0 || box.Height <= 0)
        {
            box = new Rectangle(0, 0, crop.Width, crop.Height);
        }

        Bitmap trimmed = crop.Clone(box, PixelFormat.Format32bppArgb);
        if (trimmed.Height < 80 || trimmed.Width < 120)
        {
            return trimmed;
        }

        Bitmap? repacked = TryRepackRowsWithSpacing(trimmed);
        if (repacked == null)
        {
            return trimmed;
        }

        trimmed.Dispose();
        return repacked;
    }

    // LoL chat lines have ~0-2px vertical gap, causing PP-OCRv5's detector to merge vertically aligned prefixes
    // (e.g. repeated "[队伍]" or digits) into vertical text boxes. Re-packing each detected row strip with dark
    // vertical spacing prevents cross-row merging while keeping full native color.
    private static Bitmap? TryRepackRowsWithSpacing(Bitmap trimmed)
    {
        double[] rowEnergy = ComputeRowEdgeEnergy(trimmed);
        DetectRowPitchAndPhase(rowEnergy, out int pitch, out int phase);

        var strips = new List<(int StartY, int EndY)>();
        for (int y0 = phase; y0 + pitch <= trimmed.Height; y0 += pitch)
        {
            double bandSum = 0;
            for (int y = y0; y < y0 + pitch; y++)
            {
                bandSum += rowEnergy[y];
            }

            if (bandSum / pitch >= 6.0)
            {
                strips.Add((Math.Max(0, y0 - 1), Math.Min(trimmed.Height, y0 + pitch + 1)));
            }
        }

        if (strips.Count < 2)
        {
            return null;
        }

        const int rowGap = 20;
        const int padX = 16;
        int packedHeight = rowGap + strips.Sum(s => (s.EndY - s.StartY) + rowGap);
        var packed = new Bitmap(trimmed.Width + padX * 2, packedHeight, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(packed);
        g.Clear(Color.FromArgb(14, 18, 24));
        int dstY = rowGap;
        foreach ((int startY, int endY) in strips)
        {
            int stripHeight = endY - startY;
            g.DrawImage(
                trimmed,
                new Rectangle(padX, dstY, trimmed.Width, stripHeight),
                new Rectangle(0, startY, trimmed.Width, stripHeight),
                GraphicsUnit.Pixel
            );
            dstY += stripHeight + rowGap;
        }

        return packed;
    }

    private static double[] ComputeRowEdgeEnergy(Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        int xEnd = Math.Min(width - 1, (width * 75) / 100);
        double[] energy = new double[height];

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb
        );
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] pixels = new byte[stride * height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            for (int y = 0; y < height; y++)
            {
                int row = y * stride;
                double sum = 0;
                for (int x = 1; x < xEnd; x++)
                {
                    int cur = row + x * 4;
                    int prev = cur - 4;
                    int diff =
                        Math.Abs(pixels[cur] - pixels[prev])
                        + Math.Abs(pixels[cur + 1] - pixels[prev + 1])
                        + Math.Abs(pixels[cur + 2] - pixels[prev + 2]);
                    if (diff > 60)
                    {
                        sum += diff;
                    }
                }

                energy[y] = xEnd > 1 ? sum / xEnd : 0;
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return energy;
    }

    private static void DetectRowPitchAndPhase(double[] rowEnergy, out int bestPitch, out int bestPhase)
    {
        int height = rowEnergy.Length;
        bestPitch = 20;
        double bestCorr = -1;
        int maxPitch = Math.Min(36, height / 3);
        for (int p = 14; p <= maxPitch; p++)
        {
            double corr = 0;
            for (int y = 0; y < height - p; y++)
            {
                corr += rowEnergy[y] * rowEnergy[y + p];
            }

            corr /= Math.Max(1, height - p);
            if (corr > bestCorr)
            {
                bestCorr = corr;
                bestPitch = p;
            }
        }

        bestPhase = 0;
        double bestCutEnergy = double.MaxValue;
        for (int phase = 0; phase < bestPitch; phase++)
        {
            double cutSum = 0;
            int cuts = 0;
            for (int y = phase; y < height; y += bestPitch)
            {
                cutSum += rowEnergy[y];
                cuts++;
            }

            double avgCut = cutSum / Math.Max(1, cuts);
            if (avgCut < bestCutEnergy)
            {
                bestCutEnergy = avgCut;
                bestPhase = phase;
            }
        }
    }

    public static Bitmap PrepareForOcr(Bitmap crop)
    {
        // Trim to the chat box interior, upscale 2x with white margins (Windows OCR drops glyphs touching x=0),
        // then extract the 5 fixed LoL chat text colors as continuous greyscale ink on white.
        Rectangle box = DetectChatBoxBounds(crop);
        using Bitmap trimmed = crop.Clone(box, PixelFormat.Format32bppArgb);
        Bitmap scaled = ScaleBitmapWithPadding(trimmed, trimmed.Width * 2, trimmed.Height * 2, padding: 24);
        ApplyChatColorFilter(scaled, padding: 24);
        return scaled;
    }

    public static Rectangle DetectChatBoxBounds(Bitmap crop)
    {
        int w = crop.Width;
        int h = crop.Height;
        if (w < 200 || h < 200)
        {
            return new Rectangle(0, 0, w, h);
        }

        // Keep full vertical span so bright map objects crossing the chat never slice off top/bottom chat lines;
        // only trim the left practice-tool icon sidebar and the right outside-chat margin.
        double[] colAvg = ComputeColLumaAverages(crop, h / 4, (h * 4) / 5);
        int leftX = DetectPracticeSidebarRightEdge(colAvg, w);
        int rightX = FindEdge(colAvg, (w * 72) / 100, w - 6, isDrop: false, minDelta: 14.0, fallback: (w * 84) / 100);

        int rectW = Math.Max(120, rightX - leftX);
        return Rectangle.Intersect(new Rectangle(leftX, 0, rectW, h), new Rectangle(0, 0, w, h));
    }

    private static double[] ComputeColLumaAverages(Bitmap crop, int yStart, int yEnd)
    {
        int w = crop.Width;
        double[] avg = new double[w];
        int step = Math.Max(1, (yEnd - yStart) / 64);
        for (int x = 0; x < w; x++)
        {
            double sum = 0;
            int count = 0;
            for (int y = yStart; y < yEnd; y += step)
            {
                Color c = crop.GetPixel(x, y);
                sum += (c.R + c.G + c.B) / 3.0;
                count++;
            }

            avg[x] = count > 0 ? sum / count : 0;
        }

        return avg;
    }

    private static int FindEdge(double[] series, int start, int end, bool isDrop, double minDelta, int fallback)
    {
        int bestPos = fallback;
        double bestDelta = minDelta;
        int limit = Math.Min(end, series.Length - 3);
        for (int i = Math.Max(2, start); i < limit; i++)
        {
            double delta = isDrop ? series[i - 2] - series[i + 2] : series[i + 2] - series[i - 2];
            if (delta > bestDelta)
            {
                bestDelta = delta;
                bestPos = i;
            }
        }

        return bestPos;
    }

    // Practice tool places a vertical icon bar on the far left with a bright border followed by a dark groove before chat text.
    private static int DetectPracticeSidebarRightEdge(double[] colAvg, int width)
    {
        int scanEnd = Math.Min(width / 6, colAvg.Length - 6);
        int borderX = -1;
        for (int x = Math.Min(30, scanEnd); x < scanEnd; x++)
        {
            if (colAvg[x] >= 78 && colAvg[x + 4] <= 32)
            {
                borderX = x;
                break;
            }
        }

        return borderX >= 0 ? Math.Min(width - 120, borderX + 1) : 0;
    }

    private static void ApplyChatColorFilter(Bitmap bitmap, int padding)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        int xMin = Math.Clamp(padding, 0, width);
        int xMax = Math.Clamp(width - padding, xMin, width);
        int yMin = Math.Clamp(padding, 0, height);
        int yMax = Math.Clamp(height - padding, yMin, height);

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadWrite,
            PixelFormat.Format32bppArgb
        );
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] pixels = new byte[stride * height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            for (int y = yMin; y < yMax; y++)
            {
                int row = y * stride;
                for (int x = xMin; x < xMax; x++)
                {
                    int idx = row + x * 4;
                    int b = pixels[idx];
                    int g = pixels[idx + 1];
                    int r = pixels[idx + 2];

                    int white = Math.Min(r, Math.Min(g, b)) - 118;
                    int cyan = g >= 85 ? (b - r) - 75 : 0;
                    int green = g >= 115 ? g - Math.Max(r, b) - 40 : 0;
                    int orange = Math.Min(r - b - 70, (g - 80) * 2);
                    int red = r - g - 60;

                    int strength = Math.Max(Math.Max(white, cyan), Math.Max(green, Math.Max(orange, red)));
                    byte ink = strength > 0 ? (byte)Math.Clamp(255 - strength * 5, 0, 255) : (byte)255;

                    pixels[idx] = ink;
                    pixels[idx + 1] = ink;
                    pixels[idx + 2] = ink;
                    pixels[idx + 3] = 255;
                }
            }

            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static Bitmap ScaleBitmapWithPadding(Bitmap source, int contentWidth, int contentHeight, int padding)
    {
        var scaled = new Bitmap(contentWidth + padding * 2, contentHeight + padding * 2, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(scaled);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(source, padding, padding, contentWidth, contentHeight);
        return scaled;
    }

    public static bool AreBitmapsNearlyIdentical(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height || a.Width == 0 || a.Height == 0)
        {
            return false;
        }

        int stepX = Math.Max(1, a.Width / 32);
        int stepY = Math.Max(1, a.Height / 32);
        long totalDiff = 0;
        int samples = 0;

        for (int y = 0; y < a.Height; y += stepY)
        {
            for (int x = 0; x < a.Width; x += stepX)
            {
                Color ca = a.GetPixel(x, y);
                Color cb = b.GetPixel(x, y);
                totalDiff += Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B);
                samples++;
            }
        }

        return samples > 0 && (double)totalDiff / (samples * 3) < 2.2;
    }

    private static void SendScanKey(ushort scanCode, bool keyUp)
    {
        var inputs = new Input[1];
        inputs[0] = new Input
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = 0,
                    ScanCode = scanCode,
                    Flags = KeyEventFScanCode | (keyUp ? KeyEventFKeyUp : 0),
                },
            },
        };
        _ = SendInput(1, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendMouseWheel(int delta)
    {
        var inputs = new Input[1];
        inputs[0] = new Input
        {
            Type = InputMouse,
            Union = new InputUnion
            {
                Mouse = new MouseInput { MouseData = unchecked((uint)delta), Flags = MouseEventFWheel },
            },
        };
        _ = SendInput(1, inputs, Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
