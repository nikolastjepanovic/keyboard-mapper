using System.Linq;
using KeyboardMapper.Core.Json;
using KeyboardMapper.Core.Model;
using KeyboardMapper.Core.Storage;
using Xunit;

namespace KeyboardMapper.Tests
{
    public class DeviceIdentityTests
    {
        [Fact]
        public void UsbInterfacesOfOneKeyboardShareAKey()
        {
            var mouse = DeviceIdentity.FromPath(@"\\?\HID#VID_046D&PID_C08B&MI_00#7&1a2b3c4d&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}");
            var keys = DeviceIdentity.FromPath(@"\\?\HID#VID_046D&PID_C08B&MI_01&Col01#7&2b3c4d5e&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}");
            Assert.Equal("VID_046D&PID_C08B", mouse.Key);
            Assert.Equal(mouse.Key, keys.Key);
            Assert.Equal(0x046D, mouse.VendorId);
            Assert.Equal(0xC08B, mouse.ProductId);
            Assert.StartsWith("USB", mouse.Connection);
        }

        [Fact]
        public void BluetoothLePathIsRecognised()
        {
            var id = DeviceIdentity.FromPath(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02046d_PID&b01a_REV&0008_e1f2a3b4c5d6#9&1c2d3e4f&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}");
            Assert.Equal("VID_046D&PID_B01A", id.Key);
            Assert.Equal("Bluetooth LE", id.Connection);
        }

        [Fact]
        public void DevicesWithoutUsbIdsStillGetAStableKey()
        {
            var a = DeviceIdentity.FromPath(@"\\?\HID#SYNA7DB5&Col01#5&2f1a&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}");
            var b = DeviceIdentity.FromPath(@"\\?\HID#SYNA7DB5&Col02#5&2f1a&0&0001#{378de44c-56ef-11d1-bc8c-00a0c91405dd}");
            Assert.False(a.HasIds);
            Assert.Equal("SYNA7DB5", a.Key);
            Assert.Equal(a.Key, b.Key);
        }

        [Fact]
        public void InstanceIdIsDerivedFromPath()
        {
            Assert.Equal(@"HID\VID_046D&PID_C08B&MI_00\7&1a2b&0&0000",
                DeviceIdentity.InstanceIdFromPath(@"\\?\HID#VID_046D&PID_C08B&MI_00#7&1a2b&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}"));
        }
    }

    public class SignalTests
    {
        [Theory]
        [InlineData("key:7C")]
        [InlineData("key:10D")]
        [InlineData("hid:000C:0001:0300100000")]
        public void IdsRoundTrip(string id)
        {
            var s = Signal.Parse(id);
            Assert.NotNull(s);
            Assert.Equal(id, s.Id);
        }

        [Theory]
        [InlineData("mouse:4")]
        [InlineData("key:GG")]
        [InlineData("key:00")]
        [InlineData("key:200")]
        [InlineData("nonsense")]
        [InlineData("")]
        public void BadIdsAreRejected(string id) => Assert.Null(Signal.Parse(id));

        [Fact]
        public void HidSignalKeepsPageUsageAndBytes()
        {
            var s = Signal.Hid(0xFF00, 1, new byte[] { 0x03, 0x00, 0x10 }, 0, 3);
            Assert.Equal("hid:FF00:0001:030010", s.Id);
            Assert.False(s.CanBeBlocked);
            Assert.Contains("03 00 10", s.Describe());
        }

        [Fact]
        public void DescriptionsAreReadable()
        {
            Assert.Equal("F13", Signal.Key(0x7C).Describe());
            Assert.Equal("Numpad Enter", Signal.Key(KeyNames.NumpadEnter).Describe());
            Assert.Equal("Enter", Signal.Key(0x0D).Describe());
        }
    }

    public class ActionTests
    {
        [Fact]
        public void ShortcutRoundTripsThroughJson()
        {
            var a = new KeyAction { Kind = ActionKind.Keys, Ctrl = true, Shift = true, Vk = 0x43 };
            var b = KeyAction.FromJson(Json.ParseObject(Json.Serialize(a.ToJson())));
            Assert.Equal(ActionKind.Keys, b.Kind);
            Assert.True(b.Ctrl && b.Shift && !b.Alt && !b.Win);
            Assert.Equal(0x43, b.Vk);
            Assert.Equal("Ctrl + Shift + C", b.Describe());
        }

        [Fact]
        public void TextAndLaunchRoundTripThroughJson()
        {
            var text = KeyAction.FromJson(Json.ParseObject(Json.Serialize(new KeyAction { Kind = ActionKind.Text, Text = "Kind regards,\nNikola" }.ToJson())));
            Assert.Equal(ActionKind.Text, text.Kind);
            Assert.Equal("Kind regards,\nNikola", text.Text);
            var launch = KeyAction.FromJson(Json.ParseObject(Json.Serialize(new KeyAction { Kind = ActionKind.Launch, Text = "notepad.exe", Arguments = "notes.txt" }.ToJson())));
            Assert.Equal(ActionKind.Launch, launch.Kind);
            Assert.Equal("notepad.exe", launch.Text);
            Assert.Equal("notes.txt", launch.Arguments);
            Assert.StartsWith("Opens: notepad.exe", launch.Describe());
        }

        [Fact]
        public void InvalidActionsFallBackToDefault()
        {
            Assert.True(KeyAction.FromJson(Json.ParseObject("{\"kind\":\"mousebutton\",\"button\":9}")).IsDefault);
            Assert.True(KeyAction.FromJson(Json.ParseObject("{\"kind\":\"keys\"}")).IsDefault);
            Assert.True(KeyAction.FromJson(Json.ParseObject("{\"kind\":\"text\"}")).IsDefault);
            Assert.True(KeyAction.FromJson(Json.ParseObject("{\"kind\":\"launch\",\"text\":\"  \"}")).IsDefault);
            Assert.True(KeyAction.FromJson(Json.ParseObject("{\"kind\":\"something\"}")).IsDefault);
            Assert.True(KeyAction.FromJson(null).IsDefault);
        }

        [Fact]
        public void ModifierOnlyActionIsValid() =>
            Assert.True(new KeyAction { Kind = ActionKind.Keys, Ctrl = true }.IsValid);
    }

    public class ProfileTests
    {
        [Fact]
        public void ChangedKeysAndLightingSurviveSaveAndLoad()
        {
            var store = new ProfileStore();
            var p = store.GetOrCreate("VID_1532&PID_0287", "BlackWidow");
            p.GetOrAdd(Signal.Key(0x14)).Action = new KeyAction { Kind = ActionKind.Keys, Vk = 0xA2 };
            p.GetOrAdd(Signal.Key(0x41)); // looked at, not changed
            p.Keys.Add(new MappedKey { Signal = Signal.Parse("hid:000C:0001:03E900"), Name = "Volume wheel", Learned = true });
            p.Lighting.Enabled = true;
            p.Lighting.Effect = LightEffect.Flow;
            p.Lighting.Colors = new System.Collections.Generic.List<Rgb> { new Rgb(255, 0, 0), new Rgb(0, 0, 255) };
            p.Lighting.KeyColors[7] = new Rgb(1, 2, 3);
            p.Lighting.Reactive = ReactiveMode.Ripple;

            var loaded = ProfileStore.FromJson(Json.ParseObject(Json.Serialize(store.ToJson())));
            var q = loaded.Find("vid_1532&pid_0287");
            Assert.NotNull(q);
            Assert.Equal("BlackWidow", q.DeviceName);
            Assert.Equal(2, q.Keys.Count); // the untouched key is not stored
            Assert.Equal("Volume wheel", q.Find(Signal.Parse("hid:000C:0001:03E900")).DisplayName);
            Assert.Equal(1, q.MappedCount);
            Assert.True(q.Lighting.Enabled);
            Assert.Equal(LightEffect.Flow, q.Lighting.Effect);
            Assert.Equal(2, q.Lighting.Colors.Count);
            Assert.Equal(new Rgb(1, 2, 3), q.Lighting.KeyColors[7]);
            Assert.Equal(ReactiveMode.Ripple, q.Lighting.Reactive);
        }

        [Fact]
        public void PruneDropsKeysThatHoldNothing()
        {
            var p = new KeyboardProfile { DeviceKey = "A" };
            p.GetOrAdd(Signal.Key(0x41));
            p.GetOrAdd(Signal.Key(0x42)).Name = "Boss key";
            p.Prune();
            Assert.Single(p.Keys);
        }

        [Fact]
        public void MappingTableContainsOnlyRealMappings()
        {
            var store = new ProfileStore();
            var p = store.GetOrCreate("A", "Keyboard");
            p.GetOrAdd(Signal.Key(0x41));
            Assert.Empty(store.BuildMappingTable());
            p.GetOrAdd(Signal.Key(KeyNames.NumpadEnter)).Action = new KeyAction { Kind = ActionKind.Disabled };
            var table = store.BuildMappingTable();
            Assert.Single(table);
            Assert.Equal(ActionKind.Disabled, table["a"]["key:10D"].Kind);
        }

        [Fact]
        public void SettingsRoundTrip()
        {
            var s = new AppSettings { Theme = "dark", RemappingEnabled = false, LightingEnabled = false };
            s.HiddenDevices.Add("VID_1234&PID_5678");
            s.ConfirmedKeyboards.Add("VID_0001&PID_0002");
            s.DeviceAliases["VID_1532&PID_0287"] = "Work keyboard";
            var t = AppSettings.FromJson(Json.ParseObject(Json.Serialize(s.ToJson())));
            Assert.Equal("dark", t.Theme);
            Assert.False(t.RemappingEnabled);
            Assert.False(t.LightingEnabled);
            Assert.Single(t.HiddenDevices);
            Assert.Single(t.ConfirmedKeyboards);
            Assert.Equal("Work keyboard", t.DeviceAliases["vid_1532&pid_0287"]);
        }
    }

    public class KeyNameTests
    {
        [Fact]
        public void CommonKeysHaveNames()
        {
            Assert.Equal("A", KeyNames.Name(0x41));
            Assert.Equal("F24", KeyNames.Name(0x87));
            Assert.Equal("Volume Up", KeyNames.Name(0xAF));
            Assert.Equal("Key 0xE8", KeyNames.Name(0xE8));
            Assert.True(KeyNames.IsModifier(0xA2));
            Assert.False(KeyNames.IsModifier(0x41));
        }
    }

    public class KeyCatalogTests
    {
        [Fact]
        public void EveryRowOfThePictureHasTheSameWidthAndKnownKeys()
        {
            var widths = KeyCatalog.FullSize.Select(row => row.Sum(k => k.Width)).ToList();
            Assert.All(widths, w => Assert.Equal(22.5, w, 6));
            var usages = KeyCatalog.FullSize.SelectMany(row => row).Where(k => k.Usage != 0).Select(k => k.Usage).ToList();
            Assert.Equal(usages.Count, usages.Distinct().Count());
            Assert.All(usages, u => Assert.NotNull(KeyCatalog.ByUsage(u)));
            Assert.Equal(105, usages.Count);
        }

        [Fact]
        public void FixedKeysMapToTheirCodes()
        {
            Assert.Equal(0x1B, KeyCatalog.ByUsage(0x29).FixedCode);
            Assert.Equal(KeyNames.NumpadEnter, KeyCatalog.ByUsage(0x58).FixedCode);
            Assert.Equal(0, KeyCatalog.ByUsage(0x04).FixedCode); // letters depend on the layout
            Assert.Equal(0x1E, KeyCatalog.ByUsage(0x04).Scan);
        }
    }

    public class LightingTests
    {
        private static readonly LampPoint[] Row = { new LampPoint(0, 0), new LampPoint(0.5, 0), new LampPoint(1, 0) };

        private static Rgb[] Render(LightingConfig c, double time, params LampHit[] hits)
        {
            var output = new Rgb[Row.Length];
            LightingRenderer.Render(c, Row, time, hits, output);
            return output;
        }

        [Fact]
        public void ColoursParseAndFormat()
        {
            Rgb c;
            Assert.True(Rgb.TryParse("#1a2B3c", out c));
            Assert.Equal("#1A2B3C", c.ToHex());
            Assert.True(Rgb.TryParse("f0a", out c));
            Assert.Equal(new Rgb(255, 0, 170), c);
            Assert.False(Rgb.TryParse("red", out c));
            Assert.Equal(new Rgb(255, 0, 0), Rgb.FromHsv(0, 1, 1));
            Assert.Equal(new Rgb(0, 255, 0), Rgb.FromHsv(1.0 / 3, 1, 1));
        }

        [Fact]
        public void StaticUsesTheFirstColourAndBrightness()
        {
            var c = new LightingConfig { Effect = LightEffect.Static, Brightness = 50, Colors = new System.Collections.Generic.List<Rgb> { new Rgb(200, 100, 0) } };
            Assert.All(Render(c, 3), x => Assert.Equal(new Rgb(100, 50, 0), x));
        }

        [Fact]
        public void GradientRunsFromFirstToLastColourAndFollowsTheAngle()
        {
            var c = new LightingConfig { Effect = LightEffect.Gradient, Colors = new System.Collections.Generic.List<Rgb> { new Rgb(255, 0, 0), new Rgb(0, 0, 255) } };
            var frame = Render(c, 0);
            Assert.Equal(new Rgb(255, 0, 0), frame[0]);
            Assert.Equal(new Rgb(128, 0, 128), frame[1]);
            Assert.Equal(new Rgb(0, 0, 255), frame[2]);
            c.Angle = 180;
            Assert.Equal(new Rgb(0, 0, 255), Render(c, 0)[0]);
        }

        [Fact]
        public void PaintedKeysWinOverTheEffectAndTypingWinsOverPaint()
        {
            var c = new LightingConfig { Effect = LightEffect.Spectrum, Reactive = ReactiveMode.Key, ReactiveColor = Rgb.White };
            c.KeyColors[1] = new Rgb(9, 9, 9);
            Assert.Equal(new Rgb(9, 9, 9), Render(c, 5)[1]);
            Assert.Equal(Rgb.White, Render(c, 5, new LampHit { Lamp = 1, Time = 5 })[1]);
            Assert.Equal(new Rgb(9, 9, 9), Render(c, 5 + LightingRenderer.ReactiveSeconds + 0.1, new LampHit { Lamp = 1, Time = 5 })[1]);
        }

        [Fact]
        public void RippleReachesNeighboursLater()
        {
            var c = new LightingConfig { Effect = LightEffect.Off, Reactive = ReactiveMode.Ripple, ReactiveColor = Rgb.White };
            var hit = new LampHit { Lamp = 0, Time = 0 };
            Assert.Equal(Rgb.Black, Render(c, 0.01, hit)[2]);
            Assert.True(Render(c, 0.55, hit)[1].R > 100); // the ring is passing the middle lamp
            Assert.All(Render(c, LightingRenderer.RippleSeconds + 0.1, hit), x => Assert.Equal(Rgb.Black, x));
        }

        [Fact]
        public void AnimatedEffectsChangeOverTimeAndStillOnesDoNot()
        {
            foreach (LightEffect effect in System.Enum.GetValues(typeof(LightEffect)))
            {
                var c = new LightingConfig { Effect = effect, Colors = new System.Collections.Generic.List<Rgb> { new Rgb(255, 0, 0), new Rgb(0, 0, 255) } };
                bool differs = false;
                var first = Render(c, 0.1);
                for (double t = 0.2; t < 8 && !differs; t += 0.13) differs = !Render(c, t).SequenceEqual(first);
                Assert.Equal(LightingRenderer.IsAnimated(c), differs);
            }
        }

        [Fact]
        public void SpeedMapsToASensiblePeriod()
        {
            Assert.Equal(0.5, LightingRenderer.Period(100), 3);
            Assert.True(LightingRenderer.Period(1) > 11);
            Assert.True(LightingRenderer.Period(30) > LightingRenderer.Period(60));
        }
    }

    public class KeyListReportTests
    {
        private static byte[] R(params byte[] b) { var r = new byte[22]; b.CopyTo(r, 0); return r; }

        [Fact]
        public void AKeyIsTheSameKeyAloneAfterAnotherOrTogetherWithIt()
        {
            Assert.Equal(new byte[] { 0x25 }, KeyListReport.NewlyPressed(R(4), R(4, 0x25), 22));
            Assert.Equal(new byte[] { 0x24 }, KeyListReport.NewlyPressed(R(4, 0x25), R(4, 0x25, 0x24), 22));
            Assert.Equal(new byte[] { 0x22, 0x21 }, KeyListReport.NewlyPressed(R(4), R(4, 0x22, 0x21), 22));
            Assert.Equal(new byte[] { 0x20 }, KeyListReport.NewlyPressed(null, R(4, 0x20, 0x20), 22));
        }

        [Fact]
        public void LettingOneOfSeveralKeysGoIsNotAPress()
        {
            Assert.Empty(KeyListReport.NewlyPressed(R(4, 0x25, 0x24), R(4, 0x24), 22));
            Assert.False(KeyListReport.AllReleased(R(4, 0x24), 22));
            Assert.True(KeyListReport.AllReleased(R(4), 22));
        }

        [Fact]
        public void SingleKeyReportMatchesWhatTheKeySendsAlone()
        {
            Assert.Equal(R(4, 0x23), KeyListReport.Single(4, 0x23, 22));
            Assert.Equal("hid:0001:0000:" + "0423" + new string('0', 40), Signal.Hid(1, 0, KeyListReport.Single(4, 0x23, 22), 0, 22).Id);
        }
    }

    public class RazerKeysTests
    {
        [Fact]
        public void MacroKeysAreNamedAsPrinted()
        {
            Assert.Equal("M1", RazerKeys.Name(0x20));
            Assert.Equal("M6", RazerKeys.Name(0x25));
            Assert.Null(RazerKeys.Name(0x99));
            Assert.Equal(0, RazerKeys.DefaultVirtualKey(0x20));
        }

        [Fact]
        public void MediaKeysKeepTheirFunction()
        {
            Assert.Equal(0xAD, RazerKeys.DefaultVirtualKey(0x52));
            Assert.Equal(0xB3, RazerKeys.DefaultVirtualKey(0x55));
            Assert.Equal("Mute", RazerKeys.Name(0x52));
        }
    }

    public class RazerMatrixLayoutTests
    {
        // Lamps of a BlackWidow V4 as the keyboard describes them: index:x,y(mm):key usage (hex).
        private const string Lamps = "0:18,15:0 1:41,15:29 2:79,15:3A 3:98,15:3B 4:117,15:3C 5:136,15:3D 6:164,15:3E 7:184,15:3F 8:202,15:40 9:222,15:41 10:250,15:42 11:269,15:43 12:288,15:44 13:307,15:45 14:330,15:46 15:349,15:47 16:368,15:48 17:391,23:0 18:410,23:0 19:429,23:0 20:448,23:0 21:18,40:0 22:41,40:35 23:60,40:1E 24:79,40:1F 25:98,40:20 26:117,40:21 27:136,40:22 28:155,40:23 29:174,40:24 30:193,40:25 31:212,40:26 32:231,40:27 33:250,40:2D 34:269,40:2E 35:297,40:2A 36:330,40:49 37:349,40:4A 38:368,40:4B 39:391,40:53 40:410,40:54 41:429,40:55 42:448,40:56 43:18,59:0 44:46,59:2B 45:70,59:14 46:88,59:1A 47:108,59:8 48:126,59:15 49:146,59:17 50:164,59:1C 51:184,59:18 52:202,59:C 53:222,59:12 54:240,59:13 55:260,59:2F 56:278,59:30 57:302,59:31 58:330,59:4C 59:349,59:4D 60:368,59:4E 61:391,59:5F 62:410,59:60 63:429,59:61 64:448,68:57 65:18,78:0 66:48,78:39 67:74,78:4 68:93,78:16 69:112,78:7 70:131,78:9 71:150,78:A 72:169,78:B 73:188,78:D 74:207,78:E 75:226,78:F 76:245,78:33 77:264,78:34 78:295,78:28 79:391,78:5C 80:410,78:5D 81:429,78:5E 82:18,97:0 83:53,97:E1 84:84,97:1D 85:103,97:1B 86:122,97:6 87:141,97:19 88:160,97:5 89:179,97:11 90:198,97:10 91:217,97:36 92:236,97:37 93:255,97:38 94:290,97:E5 95:349,97:52 96:391,97:59 97:410,97:5A 98:429,97:5B 99:448,106:58 100:18,116:0 101:43,116:E0 102:67,116:E3 103:91,116:E2 104:162,116:2C 105:233,116:E6 106:257,116:0 107:281,116:65 108:305,116:E4 109:330,116:50 110:349,116:51 111:368,116:4F 112:400,116:62 113:429,116:63 114:6,7:0 115:6,23:0 116:6,39:0 117:6,56:0 118:6,72:0 119:6,88:0 120:6,104:0 121:6,120:0 122:6,136:0 123:460,136:0 124:460,120:0 125:460,104:0 126:460,88:0 127:460,72:0 128:460,56:0 129:460,39:0 130:460,23:0 131:460,7:0";

        private static RazerMatrixLayout Build(int product = 0x0287)
        {
            var x = new System.Collections.Generic.List<int>(); var y = new System.Collections.Generic.List<int>(); var u = new System.Collections.Generic.List<int>();
            foreach (var part in Lamps.Split(' '))
            {
                var f = part.Split(':'); var xy = f[1].Split(',');
                x.Add(int.Parse(xy[0]) * 1000); y.Add(int.Parse(xy[1]) * 1000); u.Add(System.Convert.ToInt32(f[2], 16));
            }
            return RazerMatrixLayout.Build(0x1532, product, x, y, u);
        }

        [Fact]
        public void EveryLampGetsExactlyOneCell()
        {
            var layout = Build();
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (var row in layout.Lamp) foreach (var lamp in row) if (lamp >= 0) Assert.True(seen.Add(lamp), "lamp " + lamp + " twice");
            Assert.Equal(132, seen.Count);
        }

        [Fact]
        public void KeysSitWhereTheKeyboardExpectsThem()
        {
            var layout = Build();
            Assert.Equal(new[] { 23, 23, 23, 23, 23, 23, 9, 9 }, layout.Columns);
            Assert.Equal(0, layout.Lamp[0][1]);    // M6
            Assert.Equal(1, layout.Lamp[0][2]);    // Esc
            Assert.Equal(2, layout.Lamp[0][4]);    // F1
            Assert.Equal(20, layout.Lamp[0][22]);  // last media key
            Assert.Equal(64, layout.Lamp[2][22]);  // numpad +
            Assert.Equal(78, layout.Lamp[3][15]);  // Enter
            Assert.Equal(99, layout.Lamp[4][22]);  // numpad Enter
            Assert.Equal(100, layout.Lamp[5][1]);  // M1
            Assert.Equal(104, layout.Lamp[5][8]);  // Space
            Assert.Equal(106, layout.Lamp[5][13]); // Fn
            Assert.Equal(114, layout.Lamp[6][0]);  // left strip, top
            Assert.Equal(131, layout.Lamp[7][0]);  // right strip, top
        }

        [Fact]
        public void OtherKeyboardsKeepTheStandardPath()
        {
            Assert.Null(Build(0x0293));
            Assert.False(RazerMatrixLayout.Supports(0x046D, 0x0287));
        }
    }
}
