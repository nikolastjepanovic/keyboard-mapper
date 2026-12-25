using System.Linq;
using MouseDetector.Core.Json;
using MouseDetector.Core.Model;
using MouseDetector.Core.Storage;
using Xunit;

namespace MouseDetector.Tests
{
    public class DeviceIdentityTests
    {
        [Fact]
        public void UsbInterfacesOfOneMouseShareAKey()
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
        [InlineData("mouse:4")]
        [InlineData("wheel:3")]
        [InlineData("key:7C")]
        [InlineData("hid:FF00:0001:0300100000")]
        public void IdsRoundTrip(string id)
        {
            var s = Signal.Parse(id);
            Assert.NotNull(s);
            Assert.Equal(id, s.Id);
        }

        [Theory]
        [InlineData("mouse:9")]
        [InlineData("wheel:0")]
        [InlineData("key:GG")]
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
            Assert.Equal("Back (side button 1)", Signal.Button(4).Describe());
            Assert.Equal("Keyboard key F13", Signal.Key(0x7C).Describe());
            Assert.Equal("Wheel tilt left", Signal.Wheel(3).Describe());
        }
    }

    public class ActionTests
    {
        [Fact]
        public void ShortcutRoundTripsThroughJson()
        {
            var a = new ButtonAction { Kind = ActionKind.Keys, Ctrl = true, Shift = true, Vk = 0x43 };
            var b = ButtonAction.FromJson(Json.ParseObject(Json.Serialize(a.ToJson())));
            Assert.Equal(ActionKind.Keys, b.Kind);
            Assert.True(b.Ctrl && b.Shift && !b.Alt && !b.Win);
            Assert.Equal(0x43, b.Vk);
            Assert.Equal("Keys: Ctrl + Shift + C", b.Describe());
        }

        [Fact]
        public void InvalidActionsFallBackToDefault()
        {
            Assert.True(ButtonAction.FromJson(Json.ParseObject("{\"kind\":\"mousebutton\",\"button\":9}")).IsDefault);
            Assert.True(ButtonAction.FromJson(Json.ParseObject("{\"kind\":\"keys\"}")).IsDefault);
            Assert.True(ButtonAction.FromJson(Json.ParseObject("{\"kind\":\"something\"}")).IsDefault);
            Assert.True(ButtonAction.FromJson(null).IsDefault);
        }

        [Fact]
        public void ModifierOnlyActionIsValid() =>
            Assert.True(new ButtonAction { Kind = ActionKind.Keys, Ctrl = true }.IsValid);
    }

    public class ProfileTests
    {
        [Fact]
        public void StandardButtonsFollowTheReportedButtonCount()
        {
            var three = new MouseProfile { DeviceKey = "A" };
            three.EnsureStandardButtons(3, false);
            Assert.Equal(new[] { "mouse:1", "mouse:2", "mouse:3", "wheel:1", "wheel:2" }, three.Buttons.Select(b => b.Signal.Id));

            var five = new MouseProfile { DeviceKey = "B" };
            five.EnsureStandardButtons(8, true);
            Assert.Equal(9, five.Buttons.Count);
            five.EnsureStandardButtons(8, true);
            Assert.Equal(9, five.Buttons.Count);
        }

        [Fact]
        public void LearnedButtonsAndMappingsSurviveSaveAndLoad()
        {
            var store = new ProfileStore();
            var p = store.GetOrCreate("VID_046D&PID_C08B", "G502");
            p.EnsureStandardButtons(5, false);
            p.Find(Signal.Button(4)).Action = new ButtonAction { Kind = ActionKind.Keys, Ctrl = true, Vk = 0x43 };
            p.Buttons.Add(new MappedButton { Signal = Signal.Key(0x7C), Name = "Sniper", Learned = true, Action = new ButtonAction { Kind = ActionKind.MouseButton, Button = 3 } });

            var loaded = ProfileStore.FromJson(Json.ParseObject(Json.Serialize(store.ToJson())));
            var q = loaded.Find("vid_046d&pid_c08b");
            Assert.NotNull(q);
            Assert.Equal("G502", q.DeviceName);
            Assert.Equal(2, q.Buttons.Count); // untouched standard buttons are not stored
            q.EnsureStandardButtons(5, false);
            Assert.Equal(8, q.Buttons.Count);
            Assert.Equal("mouse:1", q.Buttons[0].Signal.Id);
            Assert.Equal("Sniper", q.Find(Signal.Key(0x7C)).DisplayName);
            Assert.Equal(2, q.MappedCount);
        }

        [Fact]
        public void MappingTableContainsOnlyRealMappings()
        {
            var store = new ProfileStore();
            var p = store.GetOrCreate("A", "Mouse");
            p.EnsureStandardButtons(5, false);
            Assert.Empty(store.BuildMappingTable());
            p.Find(Signal.Button(5)).Action = new ButtonAction { Kind = ActionKind.Disabled };
            var table = store.BuildMappingTable();
            Assert.Single(table);
            Assert.Equal(ActionKind.Disabled, table["a"]["mouse:5"].Kind);
        }

        [Fact]
        public void SettingsRoundTrip()
        {
            var s = new AppSettings { Theme = "dark", RemappingEnabled = false };
            s.HiddenDevices.Add("VID_1234&PID_5678");
            s.DeviceAliases["VID_046D&PID_C08B"] = "Work mouse";
            var t = AppSettings.FromJson(Json.ParseObject(Json.Serialize(s.ToJson())));
            Assert.Equal("dark", t.Theme);
            Assert.False(t.RemappingEnabled);
            Assert.Single(t.HiddenDevices);
            Assert.Equal("Work mouse", t.DeviceAliases["vid_046d&pid_c08b"]);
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
}
