// Build with xcrun clang -O2 -Wall -Wextra -Werror -framework AudioToolbox Offline.m -o /tmp/linecs-audio-check
// Uses the macOS generic output unit, which is pulled into these buffers and has no hardware route.
#include "../../src/RhinoHost/Mac/Audio.m"
#include <assert.h>
#include <stdio.h>

enum { Chunk = 256 };
static double sampleTime;
static void pull(Audio *audio, float *stereo, unsigned frames) {
    AudioUnitRenderActionFlags flags = 0;
    AudioTimeStamp time = { .mSampleTime=sampleTime, .mFlags=kAudioTimeStampSampleTimeValid };
    AudioBufferList buffers = { .mNumberBuffers=1, .mBuffers={{2, frames*2*sizeof(float), stereo}} };
    assert(AudioUnitRender(audio->unit, &flags, &time, 0, frames, &buffers) == noErr);
    sampleTime += frames;
}

static double measure(Audio *audio, unsigned count, float *mono) {
    double energy = 0;
    float output[Chunk*2];
    for (unsigned start = 0; start < count; start += Chunk) {
        unsigned frames = count-start;
        if (frames > Chunk) frames = Chunk;
        pull(audio, output, frames);
        for (unsigned i = 0; i < frames; i++) {
            float value = output[2*i];
            assert(value == output[2*i+1] && isfinite(value) && fabsf(value) < 1);
            energy += (double)value*value;
            if (mono) mono[start+i] = value;
        }
    }
    return sqrt(energy/count);
}

int main(void) {
    Audio *audio = createForOutput(kAudioUnitSubType_GenericOutput);
    assert(audio);
    float foot[StepFrames], shot[ShotFrames];
    assert(linecs_audio_emit(audio, Steps, 0));
    double footRms = measure(audio, StepFrames, foot);
    assert(linecs_audio_emit(audio, Shot, 0));
    double shotRms = measure(audio, ShotFrames, shot);
    double correlation = 0, footPower=0, shotPower=0;
    for (unsigned i=0; i<StepFrames; i++) {
        correlation += (double)foot[i]*shot[i];
        footPower += (double)foot[i]*foot[i];
        shotPower += (double)shot[i]*shot[i];
    }
    correlation /= sqrt(footPower*shotPower);
    assert(footRms>.01 && shotRms>.015 && fabs(correlation)<.75);
    assert(linecs_audio_emit(audio, Steps, 250));
    double footHalf = measure(audio, StepFrames, NULL);
    assert(linecs_audio_emit(audio, Shot, 900));
    double shotHalf = measure(audio, ShotFrames, NULL);
    // The peak limiter gently compresses the loudest nearby shot samples.
    assert(fabs(footHalf/footRms-.25)<.001 && fabs(shotHalf/shotRms-.25)<.001);
    assert(!linecs_audio_emit(audio, Steps, 500) && !linecs_audio_emit(audio, Shot, 1800));
    assert(!linecs_audio_emit(audio, Shot, NAN) && !linecs_audio_emit(audio, Shot, INFINITY));
    for (unsigned i=0; i<StepVoices; i++) assert(linecs_audio_emit(audio, Steps, 0));
    assert(!linecs_audio_emit(audio, Steps, 0));
    for (unsigned i=StepVoices; i<Voices; i++) assert(linecs_audio_emit(audio, Shot, 0));
    assert(!linecs_audio_emit(audio, Shot, 0));
    assert(measure(audio, Chunk, NULL) > .01);
    linecs_audio_stop(audio);
    assert(!audio->running);
    for (unsigned i=0; i<Voices; i++) assert(!atomic_load(&audio->voices[i].active));
    assert(measure(audio, Chunk, NULL) == 0);
    assert(linecs_audio_emit(audio, Shot, 0) && audio->running);
    double resumed = measure(audio, ShotFrames, NULL);
    assert(fabs(resumed-shotRms)<1e-7);
    assert(measure(audio, Chunk, NULL)==0);
    linecs_audio_destroy(audio);
    printf("{\"output\":\"CoreAudio generic output to memory\",\"sampleRate\":%d,"
           "\"stepRms\":%.8f,\"shotRms\":%.8f,\"correlation\":%.8f,\"stepHalfRangeRatio\":%.8f,"
           "\"shotHalfRangeRatio\":%.8f,\"voiceLimit\":%d,\"footstepLimit\":%d,"
           "\"silentAfterStop\":true,\"restarted\":true,\"physicalOutput\":false}\n",
           SampleRate,footRms,shotRms,correlation,footHalf/footRms,shotHalf/shotRms,Voices,StepVoices);
}
