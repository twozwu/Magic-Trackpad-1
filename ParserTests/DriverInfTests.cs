using Setup;

internal static class DriverInfTests
{
    // The parts that matter from Apple's Boot Camp driver.
    private const string Apple = """
        [Version]
        Class=HIDClass
        Provider=%AAPL%
        DriverVer = 06/21/2018,6.1.7000.0
        [Manufacturer]
        %MfgName%=Apple, NTamd64
        [Apple.NTamd64]
        %Desc%=AppleWirelessTrackpad,   BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&000205ac_PID&030e
        [Reg]
        HKR,,"LowerFilters",0x00010000,"applewtp"
        [Strings]
        AAPL    = "Apple Inc."
        MfgName = "Apple Inc."
        """;

    private static DriverInf Models(string lines) => DriverInf.Parse($"[Manufacturer]\n%M%=Dev,NTamd64\n[Dev.NTamd64]\n{lines}\n[Strings]\nM=\"x\"\nHw=\"HID\\VID_05AC&PID_030E&Col01\"");

    public static void Run(Action<string, bool> check)
    {
        var apple = DriverInf.Parse(Apple);
        check("inf: vendor driver for this trackpad", apple is { Provider: "Apple Inc.", Version: "06/21/2018,6.1.7000.0", NamesTrackpad: true, IsOurs: false, OtherDevices: 0 });
        check("inf: Windows line ends", DriverInf.Parse(Apple.ReplaceLineEndings("\r\n")) == apple);

        check("inf: other Apple devices are left alone", Models(@"%D%=I,BTHENUM\{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0265") is { NamesTrackpad: false, OtherDevices: 1 });
        check("inf: same product id, other vendor", !Models(@"%D%=I,USB\VID_046D&PID_030E").NamesTrackpad);
        check("inf: longer product id", !Models(@"%D%=I,USB\VID_05AC&PID_030E1").NamesTrackpad);
        check("inf: shared driver counts the other devices", Models("%D%=I,HID\\VID_05AC&PID_030E&Col01\n%D%=I,HID\\VID_05AC&PID_0265\n%D%=I,HID\\VID_05AC&PID_0324") is { NamesTrackpad: true, OtherDevices: 2 });
        check("inf: hardware id from a string", Models("%D%=I,%Hw%").NamesTrackpad);
        check("inf: comments do not count", !Models(@";%D%=I,HID\VID_05AC&PID_030E").NamesTrackpad);
        check("inf: only device sections count", !DriverInf.Parse("[Manufacturer]\nm=Dev\n[Other]\na=b,HID\\VID_05AC&PID_030E").NamesTrackpad);
        check("inf: semicolon inside quotes", DriverInf.Parse("[Version]\nProvider=\"a;b\" ; c").Provider == "a;b");
        check("inf: empty and damaged files", DriverInf.Parse("") is { NamesTrackpad: false, IsOurs: false } && !DriverInf.Parse("[\n=\n[]\n%=%,\"").NamesTrackpad);

        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
        var filter = DriverInf.Parse(Read("TrackpadPad.inf"));
        var ownBase = DriverInf.Parse(Read("TrackpadBase.inf"));
        check("inf: our filter is recognized", filter is { IsOurFilter: true, IsOurBase: false, NamesTrackpad: true });
        check("inf: a driver without a number is the first one", apple.Revision == 1 && DriverInf.Parse("[Strings]\nDriverRevision = \"12\"").Revision == 12);
        // Updates keep an installed driver with the same number, so a forgotten one would leave users with the old driver.
        string sources = string.Concat(new[] { "Driver.c", "Pad.h", "TrackpadPad.inf", "TrackpadBase.inf" }.Select(n => Read(n).ReplaceLineEndings("\n")));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sources)))[..16];
        check($"inf: if the driver changed, raise DriverRevision in both INF files and put {hash} here", hash == "37B3FC9C613A0729" && filter.Revision == ownBase.Revision);
        check("inf: our base is recognized", ownBase is { IsOurFilter: false, IsOurBase: true, NamesTrackpad: true, OtherDevices: 0 });
    }
}
