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
}
