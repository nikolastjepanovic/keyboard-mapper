using System.Collections.Generic;
using KeyboardMapper.Core.Json;
using KeyboardMapper.Core.Model;
using Xunit;

namespace KeyboardMapper.Tests
{
    public class SequenceTests
    {
        private static readonly Rgb Red = new Rgb(255, 0, 0), Blue = new Rgb(0, 0, 255), Green = new Rgb(0, 255, 0);

        private static List<LampPoint> Lamps(int n)
        {
            var list = new List<LampPoint>();
            for (int i = 0; i < n; i++) list.Add(new LampPoint(i / (double)(n - 1), 0));
            return list;
        }

        private static LightSequence OneClip(LightClip clip, double duration = 4)
        {
            var s = new LightSequence { Duration = duration };
            s.Tracks.Add(new LightTrack());
            s.Tracks[0].Clips.Add(clip);
            return s;
        }

        [Fact]
        public void ClipLightsOnlyItsLampsAndOnlyDuringItsTime()
        {
            var clip = new LightClip { Start = 1, Length = 1, Color = Red };
            clip.Lamps.AddRange(new[] { 1, 3 });
            var s = OneClip(clip);
            var frame = new Rgb[4];
            SequenceRenderer.Render(s, Lamps(4), 1.5, frame);
            Assert.Equal(new[] { Rgb.Black, Red, Rgb.Black, Red }, frame);

            frame = new Rgb[4];
            SequenceRenderer.Render(s, Lamps(4), 0.5, frame);
            SequenceRenderer.Render(s, Lamps(4), 2.0, frame); // the end itself is outside
            Assert.All(frame, c => Assert.Equal(Rgb.Black, c));
        }

        [Fact]
        public void EmptyLampListMeansTheWholeKeyboard()
        {
            var frame = new Rgb[5];
            SequenceRenderer.Render(OneClip(new LightClip { Length = 2, Color = Green }), Lamps(5), 0, frame);
            Assert.All(frame, c => Assert.Equal(Green, c));
        }

        [Fact]
        public void UpperTrackCoversLowerAndMutedTrackIsSkipped()
        {
            var s = new LightSequence();
            s.Tracks.Add(new LightTrack());
            s.Tracks.Add(new LightTrack());
            s.Tracks[0].Clips.Add(new LightClip { Length = 2, Color = Red });
            s.Tracks[1].Clips.Add(new LightClip { Length = 2, Color = Blue });
            var frame = new Rgb[2];
            SequenceRenderer.Render(s, Lamps(2), 0.5, frame);
            Assert.Equal(Red, frame[0]);

            s.Tracks[0].Muted = true;
            SequenceRenderer.Render(s, Lamps(2), 0.5, frame);
            Assert.Equal(Blue, frame[0]);
        }

        [Fact]
        public void FadeInBlendsWithWhatIsBelow()
        {
            var frame = new[] { Blue, Blue };
            SequenceRenderer.Render(OneClip(new LightClip { Length = 2, Color = Red, FadeIn = 1 }), Lamps(2), 0.5, frame);
            Assert.Equal(new Rgb(128, 0, 128), frame[0]);
        }

        [Fact]
        public void FadeStyleTurnsOneColourIntoTheOther()
        {
            var s = OneClip(new LightClip { Length = 2, Style = ClipStyle.Fade, Color = Red, Color2 = Blue });
            var frame = new Rgb[2];
            SequenceRenderer.Render(s, Lamps(2), 0, frame);
            Assert.Equal(Red, frame[0]);
            SequenceRenderer.Render(s, Lamps(2), 1, frame);
            Assert.Equal(new Rgb(128, 0, 128), frame[0]);
        }

        [Fact]
        public void BlinkIsOnForTheFirstHalfOfEachRepeat()
        {
            var s = OneClip(new LightClip { Length = 4, Style = ClipStyle.Blink, Color = Red, Rate = 1 });
            var frame = new Rgb[2];
            SequenceRenderer.Render(s, Lamps(2), 1.25, frame);
            Assert.Equal(Red, frame[0]);
            frame = new Rgb[2];
            SequenceRenderer.Render(s, Lamps(2), 1.75, frame);
            Assert.Equal(Rgb.Black, frame[0]);
        }

        [Fact]
        public void SweepTravelsInItsDirection()
        {
            var s = OneClip(new LightClip { Length = 1, Style = ClipStyle.Sweep, Color = Red, Color2 = Red, Rate = 1 });
            var early = new Rgb[9];
            var late = new Rgb[9];
            SequenceRenderer.Render(s, Lamps(9), 0.2, early);
            SequenceRenderer.Render(s, Lamps(9), 0.8, late);
            Assert.True(early[1].R > early[7].R);
            Assert.True(late[7].R > late[1].R);
        }

        [Fact]
        public void PlayLoopsOrStopsAfterOneRun()
        {
            var s = new LightSequence { Duration = 2 };
            Assert.Equal(0.5, new SequencePlay(s, 10, false).Position(14.5), 6);
            Assert.Equal(1.5, new SequencePlay(s, 10, true).Position(11.5), 6);
            Assert.True(new SequencePlay(s, 10, true).Position(12.1) < 0);
            Assert.True(new SequencePlay(s, 10, false).Position(9) < 0);
            Assert.Equal(0.7, SequencePlay.Frozen(s, 0.7).Position(999), 6);
            Assert.True(default(SequencePlay).Position(1) < 0);
        }

        [Fact]
        public void SequencesSitAboveTheEffectAndBelowBrightness()
        {
            var config = new LightingConfig { Enabled = true, Effect = LightEffect.Static, Brightness = 50 };
            config.Colors[0] = Blue;
            var clip = new LightClip { Length = 2, Color = Red };
            clip.Lamps.Add(0);
            var s = OneClip(clip);
            var frame = new Rgb[2];
            LightingRenderer.Render(config, Lamps(2), 20, null, new List<SequencePlay> { new SequencePlay(s, 20, false) }, frame);
            Assert.Equal(new Rgb(128, 0, 0), frame[0]);
            Assert.Equal(new Rgb(0, 0, 128), frame[1]);
        }

        [Fact]
        public void SequencesAndRulesSurviveSaving()
        {
            var config = new LightingConfig { Enabled = true };
            var clip = new LightClip { Start = 0.5, Length = 1.25, Style = ClipStyle.Sweep, Color = Red, Color2 = Green, FadeIn = 0.1, FadeOut = 0.2, Rate = 2.5, Angle = 90 };
            clip.Lamps.AddRange(new[] { 7, 3 });
            var s = OneClip(clip, 6);
            s.Name = "Show";
            s.Tracks[0].Name = "Top";
            s.Tracks[0].Muted = true;
            config.Sequences.Add(s);
            config.Rules.Add(new LightRule { Trigger = RuleTrigger.KeyPressed, Key = Signal.Key(0x41).Id, KeyName = "A", SequenceId = s.Id });
            config.Rules.Add(new LightRule { Trigger = RuleTrigger.Idle, Seconds = 45, SequenceId = s.Id });

            var back = LightingConfig.FromJson(Json.ParseObject(Json.Serialize(config.ToJson())));
            Assert.False(back.IsPristine);
            var q = Assert.Single(back.Sequences);
            Assert.Equal(s.Id, q.Id);
            Assert.Equal("Show", q.Name);
            Assert.Equal(6, q.Duration);
            Assert.True(q.Tracks[0].Muted);
            var c = Assert.Single(q.Tracks[0].Clips);
            Assert.Equal(0.5, c.Start);
            Assert.Equal(1.25, c.Length);
            Assert.Equal(ClipStyle.Sweep, c.Style);
            Assert.Equal(Green, c.Color2);
            Assert.Equal(0.2, c.FadeOut);
            Assert.Equal(2.5, c.Rate);
            Assert.Equal(90, c.Angle);
            Assert.Equal(new[] { 3, 7 }, c.Lamps);
            Assert.Equal(2, back.Rules.Count);
            Assert.Equal(RuleTrigger.KeyPressed, back.Rules[0].Trigger);
            Assert.Equal("key:41", back.Rules[0].Key);
            Assert.Equal(45, back.Rules[1].Seconds);
            Assert.Same(q, back.FindSequence(back.Rules[1].SequenceId));
        }

        [Fact]
        public void BrokenValuesAreBroughtBackIntoRange()
        {
            var o = Json.ParseObject("{\"start\":-5,\"length\":0,\"rate\":9999,\"style\":\"nonsense\",\"lamps\":[1,-2,\"x\",99999]}");
            var c = LightClip.FromJson(o);
            Assert.Equal(0, c.Start);
            Assert.Equal(LightClip.MinLength, c.Length);
            Assert.Equal(30, c.Rate);
            Assert.Equal(ClipStyle.Solid, c.Style);
            Assert.Equal(new[] { 1 }, c.Lamps);
        }

        [Fact]
        public void CloneDoesNotShareClips()
        {
            var config = new LightingConfig();
            config.Sequences.Add(OneClip(new LightClip { Color = Red }));
            var copy = config.Clone();
            copy.Sequences[0].Tracks[0].Clips[0].Color = Blue;
            Assert.Equal(Red, config.Sequences[0].Tracks[0].Clips[0].Color);
        }
    }
}
