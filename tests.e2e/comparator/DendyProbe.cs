using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using BizHawk.Emulation.Common;
using BizHawk.Emulation.Cores.Nintendo.NES;

public sealed class DendyProbe : ICoreFileProvider
{
    public static void Main(string[] args)
    {
        Database.InitializeDatabase(args[0], args[1], true);
        BootGodDb.Initialize(args[0]);
        new DendyProbe().dendy_should_repeat_the_write_and_detect_a_changed_marker(args[2]);
    }

    private void dendy_should_repeat_the_write_and_detect_a_changed_marker(string traceFile)
    {
        // Arrange
        var expected = File.ReadAllLines(traceFile);

        // Act
        var first = Observe(0x2A);
        var second = Observe(0x2A);
        var changed = Observe(0x2B);

        // Assert
        if (first.State != second.State || !first.Trace.SequenceEqual(second.Trace) ||
            first.State == changed.State || !first.Trace.SequenceEqual(expected))
        {
            throw new InvalidOperationException("Dendy marker comparison failed");
        }
    }

    private (string State, string[] Trace) Observe(byte marker)
    {
        var image = new byte[16 + 16384 + 8192];
        new byte[] { 0x4E, 0x45, 0x53, 0x1A, 1, 1 }.CopyTo(image, 0);
        new byte[] { 0xA9, marker, 0x85, 0x02, 0x4C, 0x04, 0x80 }.CopyTo(image, 16);
        image[16 + 0x3FFD] = 0x80;
        using (var hash = SHA256.Create())
        {
            Console.WriteLine("SHA256 " + BitConverter.ToString(hash.ComputeHash(image)).Replace("-", ""));
        }

        var communication = new CoreComm(Console.WriteLine, (message, duration) => Console.WriteLine(message), this, 0, null);
        var settings = new NES.NESSyncSettings
        {
            RegionOverride = NES.NESSyncSettings.Region.Dendy,
            InitialWRamStatePattern = new byte[] { 0 }
        };
        using (var core = new NES(communication, new GameInfo(), image, null, settings))
        {
            var trace = new List<string>();
            foreach (var kind in new[] { MemoryCallbackType.Read, MemoryCallbackType.Write })
            {
                core.MemoryCallbacks.Add(new MemoryCallback("System Bus", kind, "trace", (address, value, flags) =>
                {
                    if (core.TotalExecutedCycles >= 8 && core.TotalExecutedCycles <= 15)
                    {
                        trace.Add($"{core.TotalExecutedCycles} {kind} {address:X4} {value:X2}");
                    }
                    return null;
                }, null, null));
            }
            var ram = core.ServiceProvider.GetService<IMemoryDomains>()["RAM"];
            if (ram.PeekByte(2) != 0)
            {
                throw new InvalidOperationException("Expected zeroed work RAM at power-on");
            }
            core.FrameAdvance(NullController.Instance, false, false);
            var registers = core.GetCpuFlagsAndRegisters();
            var observed = ram.PeekByte(2);
            var result = $"{core.Region} {core.BoardName} frame={core.Frame} A={registers["A"].Value:X2} PC={registers["PC"].Value:X4} RAM[2]={observed:X2} cycles={core.TotalExecutedCycles}";
            Console.WriteLine(result);
            Console.WriteLine(string.Join("\n", trace));
            if (core.Region != DisplayType.Dendy || core.BoardName != "NROM" || core.Frame != 1 ||
                observed != marker || registers["A"].Value != marker)
            {
                throw new InvalidOperationException("Unexpected Dendy state");
            }
            return (result, trace.ToArray());
        }
    }

    public byte[] GetFirmware(FirmwareID id, string message) => null;
    public byte[] GetFirmwareOrThrow(FirmwareID id, string message) => throw new NotSupportedException();
    public (byte[] FW, GameInfo Game) GetFirmwareWithGameInfoOrThrow(FirmwareID id, string message) => throw new NotSupportedException();
    public string GetUserPath(string system, bool temp) => throw new NotSupportedException();
    public string GetRetroSaveRAMDirectory(IGameInfo game) => throw new NotSupportedException();
    public string GetRetroSystemPath(IGameInfo game) => throw new NotSupportedException();
}
