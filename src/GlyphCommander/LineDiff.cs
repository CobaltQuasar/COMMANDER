using System;
using System.Collections.Generic;

namespace GlyphCommander
{
    public static class LineDiff
    {
        private const long MaxMatrixCells = 4_000_000;

        public static (int Added, int Removed) Compute(string oldText, string newText)
        {
            if (string.Equals(oldText, newText, StringComparison.Ordinal))
            {
                return (0, 0);
            }

            List<string> oldLines = SplitLines(oldText ?? string.Empty);
            List<string> newLines = SplitLines(newText ?? string.Empty);

            int oldCount = oldLines.Count;
            int newCount = newLines.Count;

            if (oldCount == 0)
            {
                return (newCount, 0);
            }

            if (newCount == 0)
            {
                return (0, oldCount);
            }

            if ((long)(oldCount + 1) * (newCount + 1) > MaxMatrixCells)
            {
                return ComputeByFrequency(oldLines, newLines);
            }

            int rows = oldCount + 1;
            int cols = newCount + 1;
            int[,] lcs = new int[rows, cols];

            for (int i = oldCount - 1; i >= 0; i--)
            {
                string oldLine = oldLines[i];
                for (int j = newCount - 1; j >= 0; j--)
                {
                    if (string.Equals(oldLine, newLines[j], StringComparison.Ordinal))
                    {
                        lcs[i, j] = lcs[i + 1, j + 1] + 1;
                    }
                    else
                    {
                        int down = lcs[i + 1, j];
                        int right = lcs[i, j + 1];
                        lcs[i, j] = down >= right ? down : right;
                    }
                }
            }

            int common = lcs[0, 0];
            return (newCount - common, oldCount - common);
        }

        private static (int Added, int Removed) ComputeByFrequency(List<string> oldLines, List<string> newLines)
        {
            var oldCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string line in oldLines)
            {
                oldCounts.TryGetValue(line, out int count);
                oldCounts[line] = count + 1;
            }

            int common = 0;
            foreach (string line in newLines)
            {
                if (oldCounts.TryGetValue(line, out int count) && count > 0)
                {
                    common++;
                    oldCounts[line] = count - 1;
                }
            }

            return (newLines.Count - common, oldLines.Count - common);
        }

        private static List<string> SplitLines(string text)
        {
            var lines = new List<string>();
            if (text.Length == 0)
            {
                return lines;
            }

            int start = 0;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\r' || c == '\n')
                {
                    lines.Add(text.Substring(start, i - start));
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    i++;
                    start = i;
                }
                else
                {
                    i++;
                }
            }

            if (start < text.Length)
            {
                lines.Add(text.Substring(start));
            }

            return lines;
        }
    }
}
