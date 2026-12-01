#import <AudioToolbox/AudioToolbox.h>
#import <dispatch/dispatch.h>
#include <math.h>
#include <stdatomic.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

enum { SampleRate = 48000, Steps = 0, Shot = 1, StepFrames = 6720, ShotFrames = 11520,
       Voices = 8, StepVoices = 4 };

static float stepSamples[StepFrames], shotSamples[ShotFrames];
static dispatch_once_t bankOnce;

static float nextNoise(uint32_t *state) {
    *state = *state * 1664525u + 1013904223u;
    return (float)(*state >> 8) * (2.0f / 16777216.0f) - 1.0f;
}

static void prepareSounds(void) {
    dispatch_once(&bankOnce, ^{
        uint32_t noise = 0x74c80a5u;
        float low = 0;
        for (unsigned i = 0; i < StepFrames; i++) {
            double t = (double)i / SampleRate;
            low += 0.075f * (nextNoise(&noise) - low);
            double heel = (1 - exp(-650*t)) * exp(-39*t);
            double toe = t > 0.048 ? (1-exp(-260*(t-0.048))) * exp(-60*(t-0.048)) : 0;
            stepSamples[i] = (float)((heel + 0.5*toe) *
                (0.21*sin(2*M_PI*(98*t - 170*t*t)) + 0.39*low) * fmin(1, (StepFrames-i)/240.0));
        }
        low = 0;
        for (unsigned i = 0; i < ShotFrames; i++) {
            double t = (double)i / SampleRate;
            float white = nextNoise(&noise);
            low += 0.16f * (white - low);
            double snap = 0.61*white*exp(-85*t);
            double body = (0.27*sin(2*M_PI*(134*t - 155*t*t)) + 0.46*low)*exp(-24*t);
            shotSamples[i] = (float)((snap + body) * (1-exp(-1800*t)) * fmin(1, (ShotFrames-i)/320.0));
        }
    });
}

typedef struct {
    atomic_bool active;
    const float *samples;
    unsigned frames, cursor;
    float gain;
} Voice;

typedef struct {
    AudioUnit unit;
    bool running, unavailable;
    Voice voices[Voices];
} Audio;

// One Rhino UI producer publishes a complete voice with release semantics. The
// device callback alone advances its cursor and releases it after the last sample.
static OSStatus renderAudio(void *context, AudioUnitRenderActionFlags *flags, const AudioTimeStamp *stamp,
                            UInt32 bus, UInt32 frames, AudioBufferList *buffers) {
    (void)flags; (void)stamp; (void)bus;
    if (!buffers || buffers->mNumberBuffers != 1) return kAudio_ParamError;
    AudioBuffer *target = &buffers->mBuffers[0];
    if (!target->mData || target->mNumberChannels != 2 || frames > target->mDataByteSize/(2*sizeof(float)))
        return kAudio_ParamError;
    Audio *audio = context;
    float *out = target->mData;
    memset(out, 0, frames*2*sizeof(float));
    for (unsigned k = 0; k < Voices; k++) {
        Voice *voice = &audio->voices[k];
        if (!atomic_load_explicit(&voice->active, memory_order_acquire)) continue;
        unsigned count = voice->frames - voice->cursor;
        if (count > frames) count = frames;
        const float *sample = voice->samples + voice->cursor;
        for (unsigned i = 0; i < count; i++) out[i*2] += sample[i]*voice->gain;
        voice->cursor += count;
        if (voice->cursor == voice->frames)
            atomic_store_explicit(&voice->active, false, memory_order_release);
    }
    for (unsigned i = 0; i < frames; i++) {
        float mixed = out[i*2], excess = fabsf(mixed) - 0.8f;
        if (excess > 0) mixed = copysignf(0.8f + excess/(1 + 5*excess), mixed);
        out[i*2] = out[i*2+1] = mixed;
    }
    return noErr;
}

static Audio *createForOutput(OSType subtype) {
    const AudioComponentDescription component = {
        .componentType=kAudioUnitType_Output, .componentSubType=subtype, .componentManufacturer=kAudioUnitManufacturer_Apple
    };
    AudioComponent device = AudioComponentFindNext(NULL, &component);
    if (!device) return NULL;
    Audio *audio = calloc(1, sizeof(*audio));
    if (!audio) return NULL;
    for (unsigned i = 0; i < Voices; i++) atomic_init(&audio->voices[i].active, false);
    prepareSounds();
    const AudioStreamBasicDescription format = { .mSampleRate=SampleRate, .mFormatID=kAudioFormatLinearPCM,
        .mFormatFlags=kAudioFormatFlagsNativeFloatPacked, .mBytesPerPacket=8, .mFramesPerPacket=1,
        .mBytesPerFrame=8, .mChannelsPerFrame=2, .mBitsPerChannel=32 };
    const AURenderCallbackStruct callback = { .inputProc=renderAudio, .inputProcRefCon=audio };
    if (AudioComponentInstanceNew(device, &audio->unit) != noErr ||
        AudioUnitSetProperty(audio->unit, kAudioUnitProperty_StreamFormat, kAudioUnitScope_Input, 0,
                             &format, sizeof(format)) != noErr ||
        (subtype == kAudioUnitSubType_GenericOutput && AudioUnitSetProperty(audio->unit,
            kAudioUnitProperty_StreamFormat, kAudioUnitScope_Output, 0, &format, sizeof(format)) != noErr) ||
        AudioUnitSetProperty(audio->unit, kAudioUnitProperty_SetRenderCallback, kAudioUnitScope_Input, 0,
                             &callback, sizeof(callback)) != noErr || AudioUnitInitialize(audio->unit) != noErr) {
        if (audio->unit) AudioComponentInstanceDispose(audio->unit);
        free(audio);
        return NULL;
    }
    return audio;
}

void *linecs_audio_create(void) { return createForOutput(kAudioUnitSubType_DefaultOutput); }

int linecs_audio_emit(Audio *audio, int kind, float distance) {
    if (!audio || audio->unavailable || (kind != Steps && kind != Shot) || !isfinite(distance) || distance < 0)
        return 0;
    float range = kind == Shot ? 1800.f : 500.f;
    if (distance >= range) return 0;
    if (!audio->running) {
        if (AudioOutputUnitStart(audio->unit) != noErr) { audio->unavailable = true; return 0; }
        audio->running = true;
    }
    unsigned limit = kind == Steps ? StepVoices : Voices;
    for (unsigned n = 0; n < limit; n++) {
        // Shots use the upper slots first so ordinary footfalls can overlap.
        Voice *voice = &audio->voices[kind == Shot ? Voices-1-n : n];
        if (atomic_load_explicit(&voice->active, memory_order_acquire)) continue;
        float gain = 1.f - distance/range;
        voice->gain = gain*gain;
        voice->samples = kind == Shot ? shotSamples : stepSamples;
        voice->frames = kind == Shot ? ShotFrames : StepFrames;
        voice->cursor = 0;
        atomic_store_explicit(&voice->active, true, memory_order_release);
        return 1;
    }
    return 0;
}

void linecs_audio_stop(Audio *audio) {
    if (!audio || !audio->running) return;
    if (AudioOutputUnitStop(audio->unit) != noErr) audio->unavailable = true;
    audio->running = false;
    for (unsigned i = 0; i < Voices; i++)
        atomic_store_explicit(&audio->voices[i].active, false, memory_order_release);
}

void linecs_audio_destroy(Audio *audio) {
    if (!audio) return;
    linecs_audio_stop(audio);
    AudioUnitUninitialize(audio->unit);
    AudioComponentInstanceDispose(audio->unit);
    free(audio);
}
