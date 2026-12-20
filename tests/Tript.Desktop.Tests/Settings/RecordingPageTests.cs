// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// RecordingPage.test.tsx and the recording-page scenarios of SettingsView.test.tsx.
public sealed class RecordingPageTests
{
    private static SettingsHarness Open(Action<JsonObject>? recording = null, Action<JsonObject>? extras = null) =>
        SettingsHarness.Open("recording", SettingsHarness.Settings(settings => recording?.Invoke(settings["recording"]!.AsObject())),
            extras);

    private static RecordingPageViewModel Page(SettingsHarness harness) => harness.Page<RecordingPageViewModel>();

    private static void PushRecording(SettingsHarness harness, Action<JsonObject> recording, Action<JsonObject>? extras = null) =>
        harness.PushSettings(SettingsHarness.Settings(settings => recording(settings["recording"]!.AsObject())), "server:init", extras);

    private static IEnumerable<string> Values(SelectField field) => field.Options.Select(option => option.Value);

    private static IEnumerable<string> Labels(SelectField field) => field.Options.Select(option => option.Label);

    // ---- layout ----

    [Fact]
    public void ShowsQualityInTheDefaultConstantQualityModeAndNoBitrate()
    {
        var page = Page(Open());

        Assert.True(page.UsesQuantiser);
        Assert.False(page.ShowBitrate);
        Assert.False(page.ShowMaxBitrate);
    }

    [Fact]
    public void KeepsACustomStoredQualityVisible()
    {
        var page = Page(Open(recording => recording["quality"] = 7));

        Assert.Equal("7", page.Quality.Value);
        Assert.Equal("7 (custom)", page.Quality.Selected?.Label);
    }

    [Fact]
    public void KeepsTheEncoderAndRateControlInTheAdvancedDisclosure()
    {
        var page = Page(Open());
        Assert.False(page.AdvancedOpen);
        page.ToggleAdvancedCommand.Execute(null);
        Assert.True(page.AdvancedOpen);
    }

    // ---- recording mode ----

    [Fact]
    public void OffersReplayBufferOnlyModeAndSendsItUnchanged()
    {
        var harness = Open();
        var page = Page(harness);

        Assert.Contains("Replay buffer only (highlights without session recordings)", Labels(page.Mode));
        page.Mode.Pick("ReplayBufferOnly");
        JsonAssert.Equal("""{ "recording": { "mode": "ReplayBufferOnly" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SendsJustTheModeWhenSwitchingToSessionWithAutomaticHighlightsOff()
    {
        var harness = Open();
        Page(harness).Mode.Pick("Session");

        JsonAssert.Equal("""{ "recording": { "mode": "Session" } }""", harness.OnlyUpdate());
        Assert.Null(Page(harness).Confirmation);
    }

    [Fact]
    public void AsksForConfirmationBeforeSwitchingToSessionWithAutomaticHighlightsOn()
    {
        var harness = Open(recording => recording["automaticClipsEnabled"] = true);
        var page = Page(harness);
        page.Mode.Pick("Session");

        var dialog = Assert.IsType<ConfirmDialogViewModel>(page.Confirmation);
        Assert.Equal("Turn buffer off", dialog.ConfirmLabel);
        Assert.Equal("Keep buffer on", dialog.CancelLabel);
        harness.AssertNoUpdates();

        dialog.ConfirmCommand.Execute(null);
        JsonAssert.Equal("""{ "recording": { "mode": "Session", "automaticClipsEnabled": false } }""", harness.OnlyUpdate());
        Assert.Null(page.Confirmation);
    }

    [Fact]
    public void SendsNothingWhenTheBufferOffConfirmationIsCancelledAndPutsTheModeBack()
    {
        var harness = Open(recording => recording["automaticClipsEnabled"] = true);
        var page = Page(harness);
        page.Mode.Selected = page.Mode.Options.Single(option => option.Value == "Session");
        // A controlled <select>: the stored mode shows while the dialog asks.
        Assert.NotNull(page.Confirmation);
        Assert.Equal("SessionWithReplayBuffer", page.Mode.Value);

        page.Confirmation!.CancelCommand.Execute(null);

        Assert.Null(page.Confirmation);
        harness.AssertNoUpdates();
        Assert.Equal("SessionWithReplayBuffer", page.Mode.Value);
    }

    [Fact]
    public void RecordingModeChangeSendsAPartialRecordingPage()
    {
        var harness = Open();
        Page(harness).Mode.Pick("Session");
        JsonAssert.Equal("""{ "recording": { "mode": "Session" } }""", harness.OnlyUpdate());
    }

    // ---- maximum buffer size ----

    [Fact]
    public void CommitsTheBufferSizeUnderTheBufferPageInBytes()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal("4096", page.BufferSizeMiB);

        page.BufferSizeMiB = "2048";
        page.CommitBufferSize();

        JsonAssert.Equal("""{ "buffer": { "maxSizeBytes": 2147483648 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void RevertsANonNumericBufferSizeDraftRatherThanSendingIt()
    {
        var harness = Open();
        var page = Page(harness);
        page.BufferSizeMiB = "lots";
        page.CommitBufferSize();

        harness.AssertNoUpdates();
        Assert.Equal("4096", page.BufferSizeMiB);
    }

    [Fact]
    public void PreservesNewerTypingAcrossASelfEchoAndResyncsOnAnExternalPush()
    {
        var harness = Open();
        var page = Page(harness);
        page.Hdr.Pick("off");
        var cause = harness.LastRequestId;
        page.BufferSizeMiB = "2048";

        harness.PushSettings(SettingsHarness.Settings(settings => settings["buffer"]!["maxSizeBytes"] = 1024L * 1024 * 1024), cause);
        Assert.Equal("2048", page.BufferSizeMiB);

        harness.PushSettings(SettingsHarness.Settings(settings => settings["buffer"]!["maxSizeBytes"] = 512L * 1024 * 1024), "server:other");
        Assert.Equal("512", page.BufferSizeMiB);
    }

    // ---- HDR ----

    [Fact]
    public void ShowsHdrAsOnWhenThePushCarriesNoEnableHdr() => Assert.Equal("on", Page(Open()).Hdr.Value);

    [Fact]
    public void SendsEnableHdrFalseWhenHdrIsTurnedOff()
    {
        var harness = Open();
        Page(harness).Hdr.Pick("off");
        JsonAssert.Equal("""{ "recording": { "enableHdr": false } }""", harness.OnlyUpdate());
    }

    // ---- resolution ----

    [Fact]
    public void ResolutionIsASelectorOverTheCommonSizes()
    {
        var harness = Open();
        var page = Page(harness);
        string[] sizes = ["1280x720", "1920x1080", "2560x1440", "3840x2160"];

        Assert.Equal(sizes, Values(page.Resolution));
        Assert.Equal(sizes, Labels(page.Resolution));
        Assert.Equal("1920x1080", page.Resolution.Value);

        harness.PushSettings(cause: "server:init", extras: content => content["displayResolution"] = null);
        Assert.DoesNotContain("1920x1080 (display)", Labels(page.Resolution));
    }

    [Fact]
    public void PickingAResolutionSendsBothDimensionsAsAPartialRecordingPage()
    {
        var harness = Open();
        Page(harness).Resolution.Pick("2560x1440");
        JsonAssert.Equal("""{ "recording": { "resolutionWidth": 2560, "resolutionHeight": 1440 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void TheDisplaysOwnSizeIsMarked()
    {
        var harness = Open();
        PushRecording(harness, recording =>
        {
            recording["resolutionWidth"] = 2560;
            recording["resolutionHeight"] = 1440;
        }, content => content["displayResolution"] = new JsonObject { ["width"] = 2560, ["height"] = 1440 });
        var page = Page(harness);

        Assert.Equal(["1280x720", "1920x1080", "2560x1440", "3840x2160"], Values(page.Resolution));
        Assert.Equal(["1280x720", "1920x1080", "2560x1440 (display)", "3840x2160"], Labels(page.Resolution));
        Assert.Equal("2560x1440", page.Resolution.Value);
    }

    [Fact]
    public void ADisplaySizeOutsideTheCommonListIsOfferedSortedBySize()
    {
        var harness = Open();
        harness.PushSettings(cause: "server:init",
            extras: content => content["displayResolution"] = new JsonObject { ["width"] = 3440, ["height"] = 1440 });
        var page = Page(harness);

        Assert.Equal(["1280x720", "1920x1080", "2560x1440", "3440x1440", "3840x2160"], Values(page.Resolution));
        Assert.Equal("3440x1440 (display)", page.Resolution.Options[3].Label);

        page.Resolution.Pick("3440x1440");
        JsonAssert.Equal("""{ "recording": { "resolutionWidth": 3440, "resolutionHeight": 1440 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ResolutionKeepsShowingAStoredSizeOutsideTheListRatherThanCoercingIt()
    {
        var harness = Open();
        PushRecording(harness, recording =>
        {
            recording["resolutionWidth"] = 1600;
            recording["resolutionHeight"] = 900;
        }, content => content["displayResolution"] = new JsonObject { ["width"] = 2560, ["height"] = 1440 });
        var page = Page(harness);

        Assert.Equal(["1280x720", "1920x1080", "2560x1440", "3840x2160", "1600x900"], Values(page.Resolution));
        Assert.Equal("1600x900 (custom)", page.Resolution.Options[4].Label);
        Assert.Equal("1600x900", page.Resolution.Value);
        harness.AssertNoUpdates();
    }

    // ---- frame rate ----

    [Fact]
    public void FrameRateIsASelectorOverTheCommonValuesDefaultingTo60()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal(["30", "60", "90", "144"], Values(page.Fps));
        Assert.Equal("60", page.Fps.Value);

        page.Fps.Pick("90");
        JsonAssert.Equal("""{ "recording": { "fps": 90 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void FrameRateKeepsShowingANonPresetValueSoAPerGameOverrideIsNotLost()
    {
        var harness = Open();
        PushRecording(harness, recording => recording["fps"] = 75);
        var page = Page(harness);

        Assert.Equal(["30", "60", "90", "144", "75"], Values(page.Fps));
        Assert.Equal("75", page.Fps.Value);
    }

    // ---- encoder ----

    [Fact]
    public void EncoderIsASelectorOverTheAvailableEncodersSentBesideTheSettings()
    {
        var harness = Open();
        PushRecording(harness, recording => recording["encoder"] = "obs_x264",
            content => content["availableEncoders"] = new JsonArray("obs_x264", "ffmpeg_vaapi"));
        var page = Page(harness);

        Assert.Equal(["obs_x264", "ffmpeg_vaapi"], Values(page.Encoder));
        Assert.Equal("obs_x264", page.Encoder.Value);

        page.Encoder.Pick("ffmpeg_vaapi");
        JsonAssert.Equal("""{ "recording": { "encoder": "ffmpeg_vaapi" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void EncoderSelectorHidesUnsupportedEncodersButKeepsTheStoredOneSelectable()
    {
        var harness = Open();
        PushRecording(harness, recording => recording["encoder"] = "obs_nvenc_h264_tex",
            content => content["availableEncoders"] = new JsonArray("obs_x264"));
        var page = Page(harness);

        Assert.Equal(["obs_x264", "obs_nvenc_h264_tex"], Values(page.Encoder));
        Assert.Equal("obs_nvenc_h264_tex", page.Encoder.Value);
        Assert.Equal("NVIDIA (NVENC) (custom)", page.Encoder.Options[1].Label);
    }

    [Fact]
    public void EncoderOptionsAreLabelledByFamilyWhileTheIdIsWhatGoesOnTheWire()
    {
        var harness = Open();
        PushRecording(harness, recording => recording["encoder"] = "obs_x264",
            content => content["availableEncoders"] = new JsonArray("obs_x264", "ffmpeg_vaapi", "h264_texture_amf"));
        var page = Page(harness);

        Assert.Equal(["Software (x264)", "AMD/Intel (VAAPI)", "AMD (AMF)"], Labels(page.Encoder));
        Assert.Equal(["obs_x264", "ffmpeg_vaapi", "h264_texture_amf"], Values(page.Encoder));

        page.Encoder.Pick("h264_texture_amf");
        JsonAssert.Equal("""{ "recording": { "encoder": "h264_texture_amf" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void TwoEncodersOfOneFamilyKeepTheirIdsInTheLabel()
    {
        var harness = Open();
        harness.PushSettings(cause: "server:init",
            extras: content => content["availableEncoders"] = new JsonArray("jim_nvenc", "obs_nvenc_h264_tex", "obs_x264"));
        var labels = Labels(Page(harness).Encoder).ToList();

        Assert.Contains("NVIDIA (NVENC) (jim_nvenc)", labels);
        Assert.Contains("NVIDIA (NVENC) (obs_nvenc_h264_tex)", labels);
        Assert.Contains("Software (x264)", labels);
    }

    [Fact]
    public void AnUnrecognisedEncoderIdIsOfferedUnderItsOwnId()
    {
        var harness = Open();
        harness.PushSettings(cause: "server:init",
            extras: content => content["availableEncoders"] = new JsonArray("obs_x264", "some_future_h264_encoder"));

        Assert.Contains("some_future_h264_encoder", Labels(Page(harness).Encoder));
    }

    [Fact]
    public void EncoderFallsBackToTheStoredValuePlusObsX264WhenTheListIsUnknown()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal(["x264", "obs_x264"], Values(page.Encoder));
        Assert.Equal("x264", page.Encoder.Value);

        harness.PushSettings(cause: "server:init", extras: content => content["availableEncoders"] = null);
        Assert.Equal(["x264", "obs_x264"], Values(page.Encoder));
        Assert.Equal("x264", page.Encoder.Value);
    }

    // ---- rate control ----

    [Fact]
    public void RateControlOffersOnlyTheModesTheSelectedEncoderSupports()
    {
        var harness = Open();
        PushRecording(harness, recording => recording["encoder"] = "obs_x264",
            content => content["availableEncoders"] = new JsonArray("obs_x264", "ffmpeg_vaapi"));
        var page = Page(harness);

        Assert.Equal(["Crf", "Cbr", "Vbr"], Values(page.RateControl));
        Assert.Equal(["Constant quality (CRF)", "Constant bitrate (CBR)", "Variable bitrate (VBR)"], Labels(page.RateControl));

        PushRecording(harness, recording => recording["encoder"] = "ffmpeg_vaapi",
            content => content["availableEncoders"] = new JsonArray("obs_x264", "ffmpeg_vaapi"));
        Assert.Equal(["Cqp", "Cbr"], Values(page.RateControl));
    }

    [Fact]
    public void RateControlChangeSendsAPartialRecordingPage()
    {
        var harness = Open();
        Page(harness).RateControl.Pick("Cbr");
        JsonAssert.Equal("""{ "recording": { "rateControl": "Cbr" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void TheQualityProfileIsShownForConstantQualityAndTheBitrateForCbr()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.True(page.UsesQuantiser);
        Assert.False(page.ShowBitrate);
        Assert.False(page.ShowMaxBitrate);

        PushRecording(harness, recording => recording["rateControl"] = "Cbr");
        Assert.False(page.UsesQuantiser);
        Assert.True(page.ShowBitrate);
        Assert.Equal("15000", page.Bitrate);
        Assert.False(page.ShowMaxBitrate);
    }

    [Fact]
    public void VbrAddsTheCeilingFieldAlongsideTheTargetBitrate()
    {
        var harness = Open();
        PushRecording(harness, recording =>
        {
            recording["encoder"] = "obs_nvenc_h264_tex";
            recording["rateControl"] = "Vbr";
            recording["maxBitrateKbps"] = 24000;
        }, content => content["availableEncoders"] = new JsonArray("obs_nvenc_h264_tex"));
        var page = Page(harness);

        Assert.True(page.ShowMaxBitrate);
        Assert.Equal("15000", page.Bitrate);
        Assert.Equal("24000", page.MaxBitrate);
    }

    [Fact]
    public void ABitrateEditCommitsOnBlurAndSendsKbps()
    {
        var harness = Open(recording => recording["rateControl"] = "Cbr");
        var page = Page(harness);
        page.Bitrate = "30000";
        page.CommitBitrate();

        JsonAssert.Equal("""{ "recording": { "bitrateKbps": 30000 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ANonNumericBitrateDraftIsDiscardedRatherThanSent()
    {
        var harness = Open(recording => recording["rateControl"] = "Cbr");
        var page = Page(harness);
        page.Bitrate = "lots";
        page.CommitBitrate();

        harness.AssertNoUpdates();
        Assert.Equal("15000", page.Bitrate);
    }

    [Fact]
    public void ACeilingEditCommitsTheMaximumBitrate()
    {
        var harness = Open(recording =>
        {
            recording["encoder"] = "obs_x264";
            recording["rateControl"] = "Vbr";
        });
        var page = Page(harness);
        page.MaxBitrate = " 24000 ";
        page.CommitMaxBitrate();

        JsonAssert.Equal("""{ "recording": { "maxBitrateKbps": 24000 } }""", harness.OnlyUpdate());
        Assert.Equal("24000", page.MaxBitrate);
    }

    [Fact]
    public void AStoredModeTheEncoderCannotUseIsShownCoercedAndNothingIsSent()
    {
        var harness = Open();
        PushRecording(harness, recording =>
        {
            recording["encoder"] = "ffmpeg_vaapi";
            recording["rateControl"] = "Crf";
        }, content => content["availableEncoders"] = new JsonArray("ffmpeg_vaapi"));
        var page = Page(harness);

        Assert.Equal("Cqp", page.RateControl.Value);
        Assert.DoesNotContain("Crf", Values(page.RateControl));
        harness.AssertNoUpdates();
        Assert.Contains("does not support it", page.RateControlHint);
    }

    [Fact]
    public void RateControlRendersFromTheDefaultsWhenTheBackendSendsNoModeAtAll()
    {
        var harness = Open();
        PushRecording(harness, recording =>
        {
            recording.Remove("rateControl");
            recording.Remove("bitrateKbps");
        });
        var page = Page(harness);

        Assert.Equal("Cqp", page.RateControl.Value);
        Assert.True(page.UsesQuantiser);
    }
}
