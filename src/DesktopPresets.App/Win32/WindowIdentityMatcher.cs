using DesktopPresets.App.Models;

namespace DesktopPresets.App.Win32;

public enum WindowMatchStatus
{
    Matched,
    NotFound,
    Ambiguous,
    AccessDenied
}

public sealed record WindowMatchResult(
    WindowSpec Spec,
    WindowMatchStatus Status,
    DiscoveredWindow? MatchedWindow,
    string Note);

/// <summary>
/// Сопоставление сохранённых записей окон с живыми окнами без перемещения случайного окна при неоднозначности.
/// </summary>
public sealed class WindowIdentityMatcher
{
    public IReadOnlyList<WindowMatchResult> Match(
        IEnumerable<WindowSpec> specs,
        IReadOnlyList<DiscoveredWindow> liveWindows,
        bool allowSplashFallback = true)
    {
        var results = new List<WindowMatchResult>();
        var claimedHwnds = new HashSet<IntPtr>();

        foreach (var spec in specs)
        {
            var candidates = FindProcessCandidates(spec, liveWindows, claimedHwnds);
            if (candidates.Count == 0)
            {
                results.Add(new WindowMatchResult(spec, WindowMatchStatus.NotFound, null, "Окно не найдено."));
                continue;
            }

            if (candidates.Count > 1)
            {
                candidates = NarrowByClassAndTitle(spec, candidates);
            }

            if (candidates.Count == 1)
            {
                var win = candidates[0];
                if (!allowSplashFallback &&
                    !string.IsNullOrWhiteSpace(spec.ClassName) &&
                    !string.Equals(win.ClassName, spec.ClassName, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new WindowMatchResult(
                        spec,
                        WindowMatchStatus.NotFound,
                        null,
                        "Ожидается основное окно приложения."));
                    continue;
                }

                if (win.IsAccessDenied)
                {
                    results.Add(new WindowMatchResult(
                        spec,
                        WindowMatchStatus.AccessDenied,
                        win,
                        "Недостаточно прав для управления окном (процесс запущен с повышенными правами)."));
                    continue;
                }

                claimedHwnds.Add(win.Hwnd);
                results.Add(new WindowMatchResult(spec, WindowMatchStatus.Matched, win, "Сопоставлено."));
                continue;
            }

            results.Add(new WindowMatchResult(
                spec,
                WindowMatchStatus.Ambiguous,
                null,
                $"Найдено несколько подходящих окон ({candidates.Count}), сопоставление неоднозначно — окно не перемещено."));
        }

        return results;
    }

    private static List<DiscoveredWindow> FindProcessCandidates(
        WindowSpec spec,
        IReadOnlyList<DiscoveredWindow> liveWindows,
        HashSet<IntPtr> claimedHwnds)
    {
        var available = liveWindows.Where(w => !claimedHwnds.Contains(w.Hwnd));

        if (!string.IsNullOrWhiteSpace(spec.ExecutablePath))
        {
            var byExe = available
                .Where(w => string.Equals(w.ExecutablePath, spec.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (byExe.Count > 0)
            {
                return byExe;
            }
        }

        if (!string.IsNullOrWhiteSpace(spec.ProcessName))
        {
            return available
                .Where(w => string.Equals(w.ProcessName, spec.ProcessName, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return [];
    }

    private static List<DiscoveredWindow> NarrowByClassAndTitle(WindowSpec spec, List<DiscoveredWindow> candidates)
    {
        var narrowed = candidates;

        if (!string.IsNullOrWhiteSpace(spec.ClassName))
        {
            var byClass = narrowed
                .Where(w => string.Equals(w.ClassName, spec.ClassName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (byClass.Count > 0)
            {
                narrowed = byClass;
            }
        }

        if (narrowed.Count > 1 && !string.IsNullOrWhiteSpace(spec.TitleHint))
        {
            var exactTitle = narrowed
                .Where(w => string.Equals(w.Title, spec.TitleHint, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exactTitle.Count > 0)
            {
                return exactTitle;
            }

            var partialTitle = narrowed
                .Where(w => w.Title.Contains(spec.TitleHint, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (partialTitle.Count > 0)
            {
                return partialTitle;
            }
        }

        return narrowed;
    }
}
