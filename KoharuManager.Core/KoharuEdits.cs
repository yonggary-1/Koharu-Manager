// SPDX-License-Identifier: GPL-3.0-only
using System.Text;

namespace KoharuManager.Core;

/// <summary>
/// Koharu Manager가 Koharu에 마지막으로 써 넣은(또는 마지막으로 읽은) 번역. Koharu에서 직접 고친 글을 가려내는 데 쓴다(사용자 지시 2026-12-24).
/// Text: Koharu에 들어 있던 글(식자 줄바꿈 포함). Base: 그때 Koharu Manager에서 고른 글(줄바꿈 넣기 전). Dir: 그때의 쓰기 방향.
/// Prev: 쓰는 도중에 멈췄을 때를 위해 남긴, 쓰기 직전 글(다 쓰면 비운다).
/// </summary>
public sealed class WrittenText
{
    public string Text { get; set; } = "";
    public string Base { get; set; } = "";
    public string Dir { get; set; } = "";
    public string? Prev { get; set; }
}

/// <summary>코하루에서 읽어오기에서 어느 쪽 글을 쓸지 물을 블록. Kind: both(양쪽에서 다르게 고침), unknown(써 넣은 기록이 없음), new(Koharu에서 새로 생긴 블록).</summary>
public sealed record EditAsk(string Id, int Page, int No, string Source, string Koharu, string Mine, string Kind, bool PreferKoharu);

/// <summary>Koharu에 있는 글과 써 넣은 글을 견주는 계산.</summary>
public static class KoharuEdits
{
    static string NoSpace(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>공백·줄바꿈을 빼고 같은 글인지.</summary>
    public static bool SameWords(string a, string b) => NoSpace(a) == NoSpace(b);

    /// <summary>Koharu의 지금 글이 써 넣은 기록과 다른지(Koharu에서 고쳤는지). 지운 글(빈 글)은 고친 것으로 보지 않는다.</summary>
    public static bool Edited(string now, WrittenText w) => !string.IsNullOrWhiteSpace(now) && now != w.Text && now != w.Prev;

    /// <summary>
    /// Koharu에서 고친 글에서 식자가 넣은 줄바꿈을 걷어 낸다. 식자는 낱말 가운데서도 줄을 바꾸므로, 써 넣은 글(written)과 맞춰 보아
    /// 그대로 남은 줄바꿈은 원래 글(baseText)의 그 자리 공백으로 되돌리고, 사용자가 새로 넣은 줄바꿈은 남긴다.
    /// written이 null(기록 없음)이면 모든 줄바꿈을 식자가 넣은 것으로 보고, 원래 글과 맞춰 볼 수 없는 자리는 띄어 쓴다.
    /// </summary>
    public static string Unwrap(string now, string? written, string baseText)
    {
        now = now.Replace("\r\n", "\n");
        if (!now.Contains('\n')) return now;
        var match = Align(now, written ?? baseText);
        string? Gap(int k)   // baseText에서 공백 아닌 글자 k개 다음의 공백
        {
            int i = 0;
            for (; i < baseText.Length && k > 0; i++) if (!char.IsWhiteSpace(baseText[i])) k--;
            if (k > 0) return null;
            int s = i; while (i < baseText.Length && char.IsWhiteSpace(baseText[i])) i++;
            return i == baseText.Length ? null : baseText[s..i];
        }
        bool sameBase = written == null || SameWords(written, baseText);
        var sb = new StringBuilder();
        for (int i = 0; i < now.Length; i++)
        {
            if (now[i] != '\n') { sb.Append(now[i]); continue; }
            string? gap = null;
            if (written != null)
            {
                if (match[i] < 0) { sb.Append('\n'); continue; }   // 사용자가 넣은 줄바꿈
                if (sameBase) gap = Gap(written.Take(match[i]).Count(c => !char.IsWhiteSpace(c)));
            }
            else
            {
                // 앞뒤 글자가 원래 글에서도 이웃이면 그 사이 공백을 쓴다
                int p = i - 1, q = i + 1;
                while (p >= 0 && char.IsWhiteSpace(now[p])) p--;
                while (q < now.Length && char.IsWhiteSpace(now[q])) q++;
                if (p >= 0 && q < now.Length && match[p] >= 0 && match[q] > match[p] && baseText[(match[p] + 1)..match[q]].All(char.IsWhiteSpace))
                    gap = baseText[(match[p] + 1)..match[q]];
            }
            gap ??= " ";
            // 사용자가 옆에 공백을 넣었으면 겹치지 않게
            if (gap == " " && (sb.Length == 0 || char.IsWhiteSpace(sb[^1]) || i + 1 >= now.Length || char.IsWhiteSpace(now[i + 1]))) gap = "";
            sb.Append(gap);
        }
        return sb.ToString().Trim();
    }

    /// <summary>a의 글자마다 b에서 짝지은 자리(없으면 -1). 가장 긴 공통 부분열로, 공백보다 글자를 먼저 맞춘다.</summary>
    static int[] Align(string a, string b)
    {
        int n = a.Length, m = b.Length;
        var s = new int[n + 1, m + 1];
        static int W(char c) => char.IsWhiteSpace(c) ? 1 : 1000;
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
            {
                int v = Math.Max(s[i + 1, j], s[i, j + 1]);
                if (a[i] == b[j]) v = Math.Max(v, s[i + 1, j + 1] + W(a[i]));
                s[i, j] = v;
            }
        var r = new int[n]; Array.Fill(r, -1);
        for (int i = 0, j = 0; i < n && j < m;)
        {
            if (a[i] == b[j] && s[i, j] == s[i + 1, j + 1] + W(a[i])) { r[i] = j; i++; j++; }
            else if (s[i + 1, j] >= s[i, j + 1]) i++; else j++;
        }
        return r;
    }
}
