---
type: entity
title: "AudioMixer"
entity: AudioMixer
kind: class
entity_type: utility
target: Pinpoint.Core
path: "windows/src/Pinpoint.Core/AudioMix.cs"
lines: "8-219"
language: csharp
status: developing
partial_scan: false
last_commit_hash: "35c0a7a"
created: 2026-11-30
updated: 2026-11-30
depends_on: []
used_by:
  - "[[ScreenRecorder]]"
  - "[[VideoFile]]"
  - "[[RecordingHandoffBuilder]]"
tested_by:
  - "windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:321 AudioMixTests"
tags:
  - entity
  - windows
  - recording
  - audio
related:
  - "[[ScreenRecorder]]"
  - "[[VideoFile]]"
---

# AudioMixer (and LinearResampler, AudioMath)

## Purpose

Windows only. Mixes system audio and the microphone onto one timeline for a **screen recording**, counted in 48 kHz stereo frames from the recording's start. Each source writes where its audio belongs by the shared clock, so a source that goes quiet (system audio sends nothing while nothing plays) leaves silence instead of pulling later sound earlier (`windows/src/Pinpoint.Core/AudioMix.cs:3-7`). On macOS the system writes the audio itself. `LinearResampler` and `AudioMath` in the same file convert capture formats and prepare audio for the transcript. It lives in `Pinpoint.Core`, so it is unit tested.

## API

```csharp
public sealed class AudioMixer
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public sealed class Source { }
    public AudioMixer(int capacityFrames = SampleRate * 4);
    public const long MaxLag = SampleRate * 3 / 20;    // 150 ms
    public const long SoftLead = SampleRate * 3 / 50;  // 60 ms
    public const long MaxLead = SampleRate * 3 / 10;   // 300 ms
    public long Emitted { get; }
    public void Write(Source source, ReadOnlySpan<float> stereo, long nowFrame);
    public float[] Read(long untilFrame);
}

public sealed class LinearResampler
{
    public LinearResampler(int inputRate, int outputRate = AudioMixer.SampleRate, int channels = AudioMixer.Channels);
    public float[] Process(ReadOnlySpan<float> input);
}

public static class AudioMath
{
    public static float[] ToStereoFloat(ReadOnlySpan<byte> data, int channels, int bitsPerSample, bool isFloat);
    public static byte[] ToPcm16(ReadOnlySpan<float> samples);
    public static float[] ToMono(ReadOnlySpan<float> interleaved, int channels);
    public static float Normalize(Span<float> samples);
}
```

## Behaviour

- The mixer is a ring buffer of 4 s by default, guarded by a lock, so it is thread-safe (`AudioMix.cs:13-28`). `Emitted` is the timeline position of the next frame `Read` will hand out (`:30-31`).
- `Write` takes interleaved stereo frames that finished arriving at `nowFrame`, so they belong at `nowFrame - frames`. A source's first chunk starts there; later chunks normally follow on from the last one, so small jitter stays contiguous (`AudioMix.cs:37-69`).
- A source more than `MaxLag` (150 ms) behind the clock, such as system audio that went quiet or a slow device clock, jumps ahead and the gap stays silent. A source ahead of the clock (a late first chunk or a fast device clock) drops up to an eighth of each chunk while it is more than `SoftLead` (60 ms) ahead, easing back, and drops the whole chunk past `MaxLead` (300 ms). Frames already read or past the buffer are dropped, and sources add into the same slots (`AudioMix.cs:33-35`, `:51-68`).
- `Read(untilFrame)` returns the mix up to that frame, at most the buffer size, with silence where nothing was written, and clears what it read (`AudioMix.cs:71-89`).
- `LinearResampler` interpolates linearly and keeps its position and the previous frame between chunks, so long audio doesn't drift; equal rates pass through unchanged (`AudioMix.cs:92-136`).
- `ToStereoFloat` reads 16, 24 or 32-bit PCM or 32-bit float with any channel count, keeping the first two channels and copying mono to both. With three or more channels the centre channel, which carries dialogue, is mixed into both sides at 0.7071 (`AudioMix.cs:140-165`). `ToPcm16` clips to -1...1 and turns non-finite values into 0 (`:176-188`). `ToMono` averages the channels (`:190-203`).
- `Normalize` raises quiet audio so speech recognition hears it: it scales the peak to 0.9 (about -1 dB), at most 30 times. It returns 1 and leaves the audio alone when the peak is at most 0.0005 (silence) or the gain would be 1.5 or less (`AudioMix.cs:205-218`).

## Called by

- [[ScreenRecorder]] (Windows): `AudioInput` converts each WASAPI chunk with `ToStereoFloat`, resamples it to 48 kHz and calls `Write` with the shared clock; the pump thread calls `Read` and writes `ToPcm16` to the file (`windows/src/Pinpoint.App/ScreenRecorder.cs:338`, `:367-368`, `:246-254`).
- [[VideoFile]] `ReadSpeechAudio` uses `ToMono` and a 16 kHz mono `LinearResampler` (`windows/src/Pinpoint.App/VideoFile.cs:234`, `:219`).
- [[RecordingHandoffBuilder]] (Windows) calls `Normalize` before transcribing (`windows/src/Pinpoint.App/RecordingHandoffBuilder.cs:83`).

## Related

[[ScreenRecorder]] · [[VideoFile]] · [[RecordingHandoffBuilder]]

## Tested by

- `AudioMixTests` (`windows/tests/Pinpoint.Core.Tests/RecordingTests.cs:321-436`): `SourcesMixAtTheirClockPositions` (`:326`), `QuietSourceLeavesSilenceInsteadOfPullingSoundEarlier` (`:340`), `SmallJitterStaysContiguousAndLateFramesAreDropped` (`:355`), `SourceAheadOfTheClockEasesBack` (`:370`), `ConvertsCaptureFormatsToStereo` (`:391`), `ResamplesAcrossChunksWithoutDrift` (`:406`) and `MonoForSpeechAndNormalize` (`:423`).

## Sources

- `windows/src/Pinpoint.Core/AudioMix.cs` (lines 1-219)
