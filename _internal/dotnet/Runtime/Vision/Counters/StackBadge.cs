namespace EndfieldLogs.Runtime.Vision;

// Read a small bright numeral only inside the green four-lobed badge.
// Each row is seven probe positions, most significant bit on the left.
internal static class StackBadge
{
    private static readonly byte[][] Glyphs =
    [
        [62, 99, 65, 65, 65, 65, 65, 99, 62],
        [12, 28, 52, 4, 4, 4, 4, 4, 4],
        [62, 99, 3, 3, 6, 24, 48, 96, 127],
        [62, 99, 1, 6, 14, 1, 65, 99, 62],
        [6, 14, 30, 54, 102, 102, 127, 6, 6],
        [127, 96, 96, 126, 99, 3, 3, 99, 62],
        [12, 24, 48, 62, 99, 65, 65, 99, 62],
        [127, 3, 6, 6, 12, 12, 24, 24, 48],
        [62, 99, 65, 99, 28, 99, 65, 99, 62],
        [62, 99, 65, 65, 99, 62, 6, 12, 24],
    ];

    public static int? Read(HudSpace view, double x, double y, double scale)
    {
        HudColor Get(double dx, double dy) => view.At(x + scale * dx, y + scale * dy);
        static bool Green(HudColor c) => c.G > 77 && c.G > c.R + 17 && c.G > c.B + 8;
        int leaves = 0;
        for (int i = 0; i < 4; i++)
        {
            var (dx, dy) = PolarSamples.Directions[i * 24];
            if (Green(Get(dx * 24, dy * 24)) || Green(Get(dx * 22, dy * 22))) leaves++;
        }
        if (leaves < 2) return null;
        // A zero has a bright, continuous green ring. A dark centre alone can be the gutter of "25".
        int ring = 0;
        for (int i = 0; i < 16; i++)
        {
            var (dx, dy) = PolarSamples.Directions[i * 6];
            var c = Get(dx * 15, dy * 15);
            if (Green(c) && c.G > 162) ring++;
        }
        if (leaves >= 3 && ring >= 10) return 0;

        // The stem of a 1 may span two grey pixels after a small portrait is downsampled.
        // A single bright fragment is insufficient. Require the stem to span most of the digit.
        bool ThinStem(int left, int right)
        {
            if (view.Scale * scale >= .3) return false;
            for (int dx = left; dx <= right; dx++)
            {
                int n = 0;
                for (int dy = -12; dy <= 12; dy += 2)
                    if (Get(dx, dy) is { Min: > 94, Chroma: < 40 }) n++;
                if (n >= 9) return true;
            }
            return false;
        }

        Span<int> counts = stackalloc int[61];
        int first = 61, last = -1;
        for (int col = 0; col < counts.Length; col++)
        {
            int count = 0;
            for (int dy = -12; dy <= 12; dy += 2)
                if (Get(col - 30, dy) is { Min: > 125, Chroma: < 69 }) count++;
            counts[col] = count;
            if (count < 2 || Math.Abs(col - 30) > 23 && count < 5) continue;
            first = Math.Min(first, col); last = col;
        }
        if (last - first < 4) return null;
        // Separate runs by their gutters. Two adjacent 1s are considerably narrower than 00.
        var length = last - first < 23 ? 1 : last - first < 48 ? 2 : 3;
        // Cover one physical pixel of vertical misalignment on small, downsampled badges.
        int vertical = Math.Clamp((int)Math.Ceiling(1 / (view.Scale * scale)), 2, 4);
        int horizontal = (vertical + 1) / 2;
        int number = 0, begin = first;
        for (int i = 0; i < length; i++)
        {
            int end = last;
            if (i + 1 < length)
            {
                var mid = 30 + (int)((i + 1 - length / 2d) * 18);
                int minimum = int.MaxValue;
                for (int k = mid - 5; k <= mid + 5; k++)
                {
                    int score = counts[k] * 20 + counts[k-1] + counts[k+1] + Math.Abs(k - mid);
                    if (score < minimum) { minimum = score; end = k; }
                }
            }
            while (begin < end && counts[begin] < 2) begin++;
            int right = end;
            while (right > begin && counts[right] < 2) right--;
            int width = right - begin + 1;
            if (width is < 5 or > 24) return null;
            var centre = (begin + right) / 2d - 30;
            int best = 64, digit = -1;
            if (width <= 13 && (counts[begin..(right + 1)].IndexOfAnyInRange(9, 13) >= 0 ||
                ThinStem(begin - 30, right - 30)))
                (digit, best) = (1, 0);
            else
                for (int dy = -vertical; dy <= vertical; dy++)
                    for (int dx = -horizontal; dx <= horizontal; dx++)
                    {
                        var (match, distance) = ReadDigit(view, x + (centre + dx) * scale,
                            y + dy * scale, scale * Math.Clamp(width / 20d, .87, 1.06), scale);
                        if (distance < best) { best = distance; digit = match; }
                    }
            if (best > 19 || i == 0 && digit == 0) return null;
            number = 10 * number + digit;
            begin = end + 1;
        }
        return number;
    }

    private static (int Digit, int Distance) ReadDigit(HudSpace view, double x, double y, double sx, double sy)
    {
        Span<byte> rows = stackalloc byte[9];
        for (int i = 0; i < 9; i++)
        {
            int bits = 0;
            for (int j = 0; j < 7; j++)
            {
                var c = view.At(x + (j - 3) * 2.75 * sx, y + (i - 4) * 3 * sy);
                bits = bits * 2 + (c.Min > 118 && c.Chroma < 79 ? 1 : 0);
            }
            rows[i] = (byte)bits;
        }
        int best = 64, match = -1;
        if ((rows[0] | rows[1]) == 0 || (rows[7] | rows[8]) == 0) return (-1, 64);
        for (int digit = 0; digit < Glyphs.Length; digit++)
        {
            int count = 0;
            for (int j = 0; j < 9; j++)
                count += System.Numerics.BitOperations.PopCount((uint)(Glyphs[digit][j] ^ rows[j]));
            if (count < best) { best = count; match = digit; }
        }
        if (match == 3)
        {
            int left = 0;
            for (int j = 1; j < 4; j++)
                if ((rows[j] & 96) != 0) left++;
            if (left >= 3 && (rows[5] & 96) != 0) match = 8;
        }
        return (match, best);
    }
}
