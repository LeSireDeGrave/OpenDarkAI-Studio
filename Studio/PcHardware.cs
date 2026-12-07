using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Studio;

internal sealed record PcHardware(string Chassis, string? Cpu, string? Gpu, ulong? TotalRam, ulong? FreeRam, PcAdapter[] Adapters)
{
    internal static async Task<PcHardware> Read(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) return new("Indéterminé", null, null, null, null, []);
        var memory = new Memory { Length = (uint)Marshal.SizeOf<Memory>() };
        var hasMemory = GlobalMemoryStatusEx(ref memory);
        var fallback = new PcHardware("Indéterminé", null, null,
            hasMemory ? memory.Total : null, hasMemory ? memory.Available : null, PcAdapter.Read());
        const string query = """
            $ErrorActionPreference = 'SilentlyContinue'
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
            @{
              chassis = @((Get-CimInstance Win32_SystemEnclosure -OperationTimeoutSec 2).ChassisTypes)
              cpu = @((Get-CimInstance Win32_Processor -OperationTimeoutSec 2).Name) -join ', '
              gpu = @((Get-CimInstance Win32_VideoController -OperationTimeoutSec 2).Name) -join ', '
            } | ConvertTo-Json -Compress
            """;
        var executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(query));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, "-NoProfile -NonInteractive -EncodedCommand " + encoded)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            });
            if (process is null) return fallback;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                using var results = JsonDocument.Parse(output);
                var root = results.RootElement;
                var chassis = root.GetProperty("chassis").EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray();
                return fallback with { Chassis = Classify(chassis), Cpu = root.GetProperty("cpu").GetString(),
                    Gpu = root.GetProperty("gpu").GetString() };
            }
            finally
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return fallback; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException or IOException
            or InvalidOperationException or KeyNotFoundException) { return fallback; }
    }

    internal static string Classify(int[] chassis)
    {
        var portable = chassis.Any(x => x is 8 or 9 or 10 or 14 or 30 or 31 or 32);
        var desktop = chassis.Any(x => x is 3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 24 or 35 or 36);
        return portable == desktop ? "Indéterminé" : portable ? "Portable" : "Fixe";
    }

    internal static PcPower Power()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemPowerStatus(out var state)) return new("Indéterminée", null);
        return new(state.AcLine switch { 0 => "Sur batterie", 1 => "Sur secteur", _ => "Indéterminée" },
            state.Saver switch { 0 => false, 1 => true, _ => null });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Length, Load;
        public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlags, BatteryPercent, Saver;
        public uint Lifetime, FullLifetime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus power);
}

internal sealed record PcPower(string Source, bool? Saver);
