using System.Diagnostics;
using System.IO;
using DesktopPresets.App.Models;
using Microsoft.Win32;

namespace DesktopPresets.App.Services;

/// <summary>
/// Проверка и открытие HTTP/HTTPS URL в браузере по умолчанию или в выбранном Chrome/Edge/Firefox.
/// </summary>
public sealed class UrlLaunchService
{
    public static (bool IsValid, Uri? Uri, string? Error) ValidateHttpUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return (false, null, "Введите URL.");
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return (false, null, "Некорректный формат URL.");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, "Разрешены только адреса с протоколами http:// и https://.");
        }

        return (true, uri, null);
    }

    public ActionExecutionResult Launch(LaunchAction action)
    {
        var (isValid, uri, error) = ValidateHttpUrl(action.Url);
        if (!isValid || uri is null)
        {
            return new ActionExecutionResult(false, error ?? "Некорректный URL.");
        }

        try
        {
            if (action.Browser == UrlBrowser.Default)
            {
                var psi = new ProcessStartInfo(uri.AbsoluteUri)
                {
                    UseShellExecute = true
                };
                using var process = Process.Start(psi);
                return new ActionExecutionResult(true, $"Открыто в браузере по умолчанию: {uri.AbsoluteUri}", TryGetProcessId(process));
            }

            var browserExe = FindBrowserExecutable(action.Browser);
            if (string.IsNullOrWhiteSpace(browserExe))
            {
                return new ActionExecutionResult(
                    false,
                    $"Выбранный браузер ({GetBrowserDisplayName(action.Browser)}) не найден в системе. Переключение на другой браузер не выполняется.");
            }

            var browserPsi = new ProcessStartInfo
            {
                FileName = browserExe,
                UseShellExecute = false
            };
            browserPsi.ArgumentList.Add(uri.AbsoluteUri);

            using var browserProcess = Process.Start(browserPsi);
            return new ActionExecutionResult(
                true,
                $"Открыто в {GetBrowserDisplayName(action.Browser)}: {uri.AbsoluteUri}",
                TryGetProcessId(browserProcess));
        }
        catch (Exception ex)
        {
            return new ActionExecutionResult(false, $"Ошибка открытия URL: {ex.Message}");
        }
    }

    public static string? FindBrowserExecutable(UrlBrowser browser)
    {
        var (exeName, startMenuKeys) = browser switch
        {
            UrlBrowser.Chrome => ("chrome.exe", new[] { "Google Chrome" }),
            UrlBrowser.Edge => ("msedge.exe", new[] { "Microsoft Edge" }),
            UrlBrowser.Firefox => ("firefox.exe", new[] { "FIREFOX.EXE", "Mozilla Firefox" }),
            _ => (string.Empty, Array.Empty<string>())
        };

        if (string.IsNullOrEmpty(exeName))
        {
            return null;
        }

        foreach (var (hive, view) in new[]
        {
            (RegistryHive.CurrentUser, RegistryView.Default),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32)
        })
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var appPathKey = baseKey.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
            if (appPathKey?.GetValue(null) is string appPath)
            {
                var cleaned = CleanCommandPath(appPath);
                if (File.Exists(cleaned))
                {
                    return cleaned;
                }
            }
        }

        foreach (var (hive, view) in new[]
        {
            (RegistryHive.CurrentUser, RegistryView.Default),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32)
        })
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            foreach (var smKeyName in startMenuKeys)
            {
                using var cmdKey = baseKey.OpenSubKey($@"SOFTWARE\Clients\StartMenuInternet\{smKeyName}\shell\open\command");
                if (cmdKey?.GetValue(null) is string cmdValue)
                {
                    var cleaned = CleanCommandPath(cmdValue);
                    if (File.Exists(cleaned))
                    {
                        return cleaned;
                    }
                }
            }
        }

        return null;
    }

    public static string GetBrowserDisplayName(UrlBrowser browser) => browser switch
    {
        UrlBrowser.Default => "Браузер по умолчанию Windows",
        UrlBrowser.Chrome => "Google Chrome",
        UrlBrowser.Edge => "Microsoft Edge",
        UrlBrowser.Firefox => "Mozilla Firefox",
        _ => browser.ToString()
    };

    private static string CleanCommandPath(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                return trimmed[1..endQuote];
            }
        }

        var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return trimmed[..(exeIdx + 4)].Trim('"');
        }

        return trimmed.Trim('"');
    }

    private static int? TryGetProcessId(Process? process)
    {
        if (process is null)
        {
            return null;
        }

        try
        {
            return process.Id;
        }
        catch
        {
            return null;
        }
    }
}
