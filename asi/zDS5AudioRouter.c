/*
 * zDS5AudioRouter.asi — Watch Dogs 1 (XAudio2 2.7) Center-Channel Exclusive Pad Speaker Router
 *
 * Hooks XAudio2_7.dll COM vtables (CreateSourceVoice #8, SubmitSourceBuffer #21),
 * chains cleanly with WDForceStereo.asi (which hooks SetOutputMatrix #16 / CreateMasteringVoice #10).
 *
 * When DS5WatchDogs.exe signals routeMode=1 (Police Radio / Eavesdrop) or routeMode=2 (Auto Phone-EQ on FC),
 * cleanly fades Channel 2 (FC / Center) OUT of the TV 5.1 stream (zero echo on TV!) and streams raw FC
 * through lock-free shared memory ("Local\DS5WatchDogs_AudioRouter") straight to the DualSense Speaker.
 */

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objbase.h>
#include <mmreg.h>
#include <stdint.h>
#include <stdio.h>
#include <math.h>
#include <string.h>

/* ── Shared Memory ABI (must match AudioRouterClient.cs) ─────────────────── */
#define SHM_NAME     "Local\\DS5WatchDogs_AudioRouter"
#define SHM_MAGIC    0x44533541u /* 'DS5A' */
#define SHM_VERSION  1u
#define RING_SAMPLES 32768u
#define RING_MASK    (RING_SAMPLES - 1u)

typedef struct {
    uint32_t magic;
    uint32_t version;
    uint32_t sampleRate;
    uint32_t channels;
    uint32_t formatTag;
    uint32_t bitsPerSample;
    volatile uint32_t routeMode;   /* 0=TV normal, 1=Force divert FC->Pad, 2=Auto Phone-EQ on FC */
    volatile uint32_t padActive;   /* 1 while actively diverting FC to Pad */
    volatile float fcRms;
    volatile float fcVoiceRms;
    volatile float fcLowRms;
    volatile uint32_t writePos;
    volatile uint32_t readPos;
    float ring[RING_SAMPLES];
} DS5AudioShm;

/* ── XAudio2 2.7 exact ABI (#pragma pack(push, 1)) ───────────────────────── */
#pragma pack(push, 1)
typedef struct {
    UINT32 Flags;
    UINT32 AudioBytes;
    const BYTE* pAudioData;
    UINT32 PlayBegin;
    UINT32 PlayLength;
    UINT32 LoopBegin;
    UINT32 LoopLength;
    UINT32 LoopCount;
    void* pContext;
} XA2_BUFFER;
#pragma pack(pop)

/* CLSID_XAudio2 (2.7): {5a508685-a254-4fba-9b82-9a24b00306af} */
static const GUID CLSID_XA27 = {
    0x5a508685, 0xa254, 0x4fba, { 0x9b, 0x82, 0x9a, 0x24, 0xb0, 0x03, 0x06, 0xaf }
};
/* IID_IXAudio2 (2.7):  {8bcf1f58-9fe7-4583-8ac6-e2adc465c8bb} */
static const GUID IID_IXA27 = {
    0x8bcf1f58, 0x9fe7, 0x4583, { 0x8a, 0xc6, 0xe2, 0xad, 0xc4, 0x65, 0xc8, 0xbb }
};

typedef HRESULT (STDMETHODCALLTYPE *PFN_CreateSourceVoice)(
    void* pThis,
    void** ppSourceVoice,
    const WAVEFORMATEX* pSourceFormat,
    UINT32 Flags,
    float MaxFrequencyRatio,
    void* pCallback,
    const void* pSendList,
    const void* pEffectChain);

typedef HRESULT (STDMETHODCALLTYPE *PFN_SubmitSourceBuffer)(
    void* pThis,
    const XA2_BUFFER* pBuffer,
    const void* pBufferWMA);

typedef ULONG (STDMETHODCALLTYPE *PFN_Release)(void* pThis);

/* ── Globals ─────────────────────────────────────────────────────────────── */
static HMODULE g_hSelf = NULL;
static HANDLE g_hShm = NULL;
static DS5AudioShm* g_shm = NULL;

static PFN_CreateSourceVoice g_origCreateSourceVoice = NULL;
static PFN_SubmitSourceBuffer g_origSubmitSourceBuffer = NULL;

static void* volatile g_trackedVoice = NULL;
static uint32_t g_trackedRate = 48000;
static uint32_t g_trackedChannels = 0;
static uint32_t g_trackedFormatTag = 0; /* 1=PCM, 3=IEEE_FLOAT */
static uint32_t g_trackedBits = 0;

/* Safe round-robin buffer pool so we never mutate read-only game memory */
#define POOL_SLOTS 16
static BYTE* g_pool[POOL_SLOTS] = { 0 };
static UINT32 g_poolCap[POOL_SLOTS] = { 0 };
static uint32_t g_poolIdx = 0;

/* Isolated FC 5-band analyzer (2nd-order steep slopes so phone speech 1.2-3kHz NEVER leaks into >4.6kHz air!):
 *   b1 = 110-340Hz   (2nd-order LP chest bass — strong in live Aiden/pedestrians, rolled off in phone/radio)
 *   b2 = 340-720Hz   (low-mid body)
 *   b3 = 720-2700Hz  (telephone/radio core)
 *   b4 = 2700-4600Hz (high-mid presence)
 *   b5 = >4600Hz     (2nd-order HP live air/sibilance — strong in live Aiden/pedestrians, -20dB cut in phone/radio)
 */
static float g_vHp = 0.0f, g_vPrev = 0.0f, g_vLp = 0.0f;
static float g_lHp = 0.0f, g_lPrev = 0.0f, g_lLp1 = 0.0f, g_lLp2 = 0.0f;
static float g_hHp1 = 0.0f, g_hPrev1 = 0.0f, g_hHp2 = 0.0f, g_hPrev2 = 0.0f;
static float g_lmHp = 0.0f, g_lmPrev = 0.0f, g_lmLp = 0.0f;
static float g_hmHp = 0.0f, g_hmPrev = 0.0f, g_hmLp = 0.0f;
static float g_vHpCoef = 0.91f, g_vLpCoef = 0.26f;
static float g_lHpCoef = 0.985f, g_lLpCoef = 0.042f;
static float g_hHpCoef = 0.62f;
static float g_lmHpCoef = 0.957f, g_lmLpCoef = 0.086f;
static float g_hmHpCoef = 0.739f, g_hmLpCoef = 0.376f;

/* 150ms EMA timbre envelope (separates telephone caller from live Aiden/pedestrians cleanly without syllable flicker) */
static float g_emaL = 0.0f, g_emaLm = 0.0f, g_emaV = 0.0f, g_emaH = 0.0f;
static float g_emaFc = 0.0f, g_emaLr = 0.0f;
static int g_silenceBuffers = 0;

static float g_divertGain = 0.0f;
static int g_phoneHitStreak = 0;
static int g_liveVoiceStreak = 0;
static int g_phoneHoldBuffers = 0;
static int g_callSessionBuffers = 0; /* 16s active call session memory: ignores loud engine/traffic (fclr) between call lines! */
static uint32_t g_logSubmitCount = 0;

static CRITICAL_SECTION g_cs;

static void LogMsg(const char* fmt, ...) {
    char path[MAX_PATH];
    if (GetModuleFileNameA(g_hSelf, path, MAX_PATH) == 0) return;
    char* slash = strrchr(path, '\\');
    if (slash) strcpy(slash + 1, "DS5AudioRouter.log");
    else strcpy(path, "DS5AudioRouter.log");

    FILE* f = fopen(path, "a");
    if (!f) return;
    va_list ap;
    va_start(ap, fmt);
    vfprintf(f, fmt, ap);
    fprintf(f, "\n");
    va_end(ap);
    fclose(f);
}

static void InitFilterCoefs(uint32_t sr) {
    if (sr == 0) sr = 48000;
    double dt = 1.0 / (double)sr;
    const double pi2 = 6.283185307179586;

    double rcVh = 1.0 / (pi2 * 720.0);
    double rcVl = 1.0 / (pi2 * 2700.0);
    g_vHpCoef = (float)(rcVh / (rcVh + dt));
    g_vLpCoef = (float)(dt / (rcVl + dt));

    double rcLh = 1.0 / (pi2 * 110.0);
    double rcLl = 1.0 / (pi2 * 340.0);
    g_lHpCoef = (float)(rcLh / (rcLh + dt));
    g_lLpCoef = (float)(dt / (rcLl + dt));

    double rcHh = 1.0 / (pi2 * 4600.0);
    g_hHpCoef = (float)(rcHh / (rcHh + dt));

    double rcLmh = 1.0 / (pi2 * 340.0);
    double rcLml = 1.0 / (pi2 * 720.0);
    g_lmHpCoef = (float)(rcLmh / (rcLmh + dt));
    g_lmLpCoef = (float)(dt / (rcLml + dt));

    double rcHmh = 1.0 / (pi2 * 2700.0);
    double rcHml = 1.0 / (pi2 * 4600.0);
    g_hmHpCoef = (float)(rcHmh / (rcHmh + dt));
    g_hmLpCoef = (float)(dt / (rcHml + dt));
}

static int PatchVtableSlot(void* pObj, int slotIndex, void* newFn, void** outOrig) {
    if (!pObj) return 0;
    void** vtbl = *(void***)pObj;
    if (!vtbl) return 0;
    if (vtbl[slotIndex] == newFn) return 1;

    DWORD oldProt = 0;
    if (!VirtualProtect(&vtbl[slotIndex], sizeof(void*), PAGE_EXECUTE_READWRITE, &oldProt))
        return 0;
    if (outOrig && !*outOrig) *outOrig = vtbl[slotIndex];
    vtbl[slotIndex] = newFn;
    DWORD dummy = 0;
    VirtualProtect(&vtbl[slotIndex], sizeof(void*), oldProt, &dummy);
    return 1;
}

static uint16_t ExtractEffectiveFormatTag(const WAVEFORMATEX* wf) {
    if (!wf) return 0;
    if (wf->wFormatTag == WAVE_FORMAT_EXTENSIBLE && wf->cbSize >= 22) {
        const WAVEFORMATEXTENSIBLE* wfe = (const WAVEFORMATEXTENSIBLE*)wf;
        /* SubFormat Data1: 1=PCM, 3=IEEE_FLOAT */
        return (uint16_t)(wfe->SubFormat.Data1 & 0xFFFFu);
    }
    return wf->wFormatTag;
}

static BYTE* AcquirePoolBuffer(UINT32 needBytes) {
    uint32_t slot = (g_poolIdx++) % POOL_SLOTS;
    if (g_poolCap[slot] < needBytes) {
        BYTE* nb = (BYTE*)HeapAlloc(GetProcessHeap(), 0, needBytes);
        if (!nb) return NULL;
        if (g_pool[slot]) HeapFree(GetProcessHeap(), 0, g_pool[slot]);
        g_pool[slot] = nb;
        g_poolCap[slot] = needBytes;
    }
    return g_pool[slot];
}

static HRESULT STDMETHODCALLTYPE Hook_SubmitSourceBuffer(
    void* pThis,
    const XA2_BUFFER* pBuffer,
    const void* pBufferWMA)
{
    if (!g_origSubmitSourceBuffer) return E_FAIL;

    if (pThis != g_trackedVoice || !pBuffer || !pBuffer->pAudioData || pBuffer->AudioBytes == 0 || !g_shm) {
        return g_origSubmitSourceBuffer(pThis, pBuffer, pBufferWMA);
    }

    int isFloat32 = (g_trackedFormatTag == 3 && g_trackedBits == 32);
    int isPcm16   = (g_trackedFormatTag == 1 && g_trackedBits == 16);
    if (g_trackedChannels != 6 || (!isFloat32 && !isPcm16)) {
        return g_origSubmitSourceBuffer(pThis, pBuffer, pBufferWMA);
    }

    uint32_t frameBytes = isFloat32 ? (6u * 4u) : (6u * 2u);
    uint32_t frames = pBuffer->AudioBytes / frameBytes;
    if (frames == 0) {
        return g_origSubmitSourceBuffer(pThis, pBuffer, pBufferWMA);
    }

    EnterCriticalSection(&g_cs);

    /* 1. Analyze pure isolated FC (Channel 2 of 6) across 5 bands + FL/FR & SL/SR context */
    double fcSq = 0.0, lrSq = 0.0, srSq = 0.0;
    double vSq = 0.0, lSq = 0.0, hSq = 0.0, lmSq = 0.0, hmSq = 0.0;
    float peakFc = 0.0f;
    const float* srcF = (const float*)pBuffer->pAudioData;
    const int16_t* srcS = (const int16_t*)pBuffer->pAudioData;

    for (uint32_t i = 0; i < frames; i++) {
        float fl = isFloat32 ? srcF[i * 6u + 0u] : (srcS[i * 6u + 0u] * (1.0f / 32768.0f));
        float fr = isFloat32 ? srcF[i * 6u + 1u] : (srcS[i * 6u + 1u] * (1.0f / 32768.0f));
        float fc = isFloat32 ? srcF[i * 6u + 2u] : (srcS[i * 6u + 2u] * (1.0f / 32768.0f));
        float sl = isFloat32 ? srcF[i * 6u + 4u] : (srcS[i * 6u + 4u] * (1.0f / 32768.0f));
        float sr = isFloat32 ? srcF[i * 6u + 5u] : (srcS[i * 6u + 5u] * (1.0f / 32768.0f));

        float afc = fabsf(fc);
        if (afc > peakFc) peakFc = afc;
        fcSq += (double)fc * (double)fc;
        lrSq += 0.5 * ((double)fl * (double)fl + (double)fr * (double)fr);
        srSq += 0.5 * ((double)sl * (double)sl + (double)sr * (double)sr);

        g_vHp = g_vHpCoef * (g_vHp + fc - g_vPrev);
        g_vPrev = fc;
        g_vLp += g_vLpCoef * (g_vHp - g_vLp);
        vSq += (double)g_vLp * (double)g_vLp;

        g_lHp = g_lHpCoef * (g_lHp + fc - g_lPrev);
        g_lPrev = fc;
        g_lLp1 += g_lLpCoef * (g_lHp - g_lLp1);
        g_lLp2 += g_lLpCoef * (g_lLp1 - g_lLp2);
        lSq += (double)g_lLp2 * (double)g_lLp2;

        g_hHp1 = g_hHpCoef * (g_hHp1 + fc - g_hPrev1);
        g_hPrev1 = fc;
        g_hHp2 = g_hHpCoef * (g_hHp2 + g_hHp1 - g_hPrev2);
        g_hPrev2 = g_hHp1;
        hSq += (double)g_hHp2 * (double)g_hHp2;

        g_lmHp = g_lmHpCoef * (g_lmHp + fc - g_lmPrev);
        g_lmPrev = fc;
        g_lmLp += g_lmLpCoef * (g_lmHp - g_lmLp);
        lmSq += (double)g_lmLp * (double)g_lmLp;

        g_hmHp = g_hmHpCoef * (g_hmHp + fc - g_hmPrev);
        g_hmPrev = fc;
        g_hmLp += g_hmLpCoef * (g_hmHp - g_hmLp);
        hmSq += (double)g_hmLp * (double)g_hmLp;
    }

    float fcRms = (float)sqrt(fcSq / (double)frames);
    float lrRms = (float)sqrt(lrSq / (double)frames);
    float vRms  = (float)sqrt(vSq  / (double)frames);
    float lRms  = (float)sqrt(lSq  / (double)frames);
    float hRms  = (float)sqrt(hSq  / (double)frames);
    float lmRms = (float)sqrt(lmSq / (double)frames);
    (void)srSq; (void)hmSq; (void)peakFc;

    g_shm->fcRms = fcRms;
    g_shm->fcVoiceRms = vRms;
    g_shm->fcLowRms = lRms;

    if (g_logSubmitCount < 3) {
        g_logSubmitCount++;
        LogMsg("SubmitSourceBuffer #%u: bytes=%u frames=%u fmt=%u bits=%u fcRms=%.4f vRms=%.4f lRms=%.4f hRms=%.4f",
               g_logSubmitCount, pBuffer->AudioBytes, frames, g_trackedFormatTag, g_trackedBits, fcRms, vRms, lRms, hRms);
    }

    /* 2. Decide target divert gain (0 = normal TV, 1 = exclusive DualSense Speaker) */
    uint32_t mode = g_shm->routeMode;
    /* Safety watchdog: if DS5WatchDogs.exe stops reading for >330ms, auto-restore TV FC so audio never goes mute! */
    uint32_t backlog = g_shm->writePos - g_shm->readPos;
    if (backlog > 16000u) {
        mode = 0u;
    }
    float targetDivert = 0.0f;

    /* Update 150ms speaker-timbre EMA envelope (resets cleanly after 180ms speaker pause for clean Aiden/caller handoff) */
    if (fcRms < 0.0045f) {
        if (g_silenceBuffers < 100) g_silenceBuffers++;
        if (g_silenceBuffers >= 18) {
            g_emaL = g_emaLm = g_emaV = g_emaH = g_emaFc = g_emaLr = 0.0f;
            g_phoneHitStreak = 0;
            g_liveVoiceStreak = 0;
            g_phoneHoldBuffers = 0;
        }
    } else {
        g_silenceBuffers = 0;
        float a = (g_emaFc < 0.002f) ? 1.0f : 0.08f; /* ~120-150ms time constant at 10ms/buffer */
        g_emaL  = g_emaL  * (1.0f - a) + lRms  * a;
        g_emaLm = g_emaLm * (1.0f - a) + lmRms * a;
        g_emaV  = g_emaV  * (1.0f - a) + vRms  * a;
        g_emaH  = g_emaH  * (1.0f - a) + hRms  * a;
        g_emaFc = g_emaFc * (1.0f - a) + fcRms * a;
        g_emaLr = g_emaLr * (1.0f - a) + lrRms * a;
    }

    float vl   = g_emaV  / (g_emaL + 1e-6f);
    float v12  = g_emaV  / (g_emaL + g_emaLm + 1e-6f);
    float vh   = g_emaV  / (g_emaH + 1e-6f);
    float fclr = g_emaFc / (g_emaLr + 1e-5f);

    if (g_callSessionBuffers > 0) g_callSessionBuffers--;

    /* Empirically calibrated on Watch Dogs 1 real speech telemetry (0/1379 false triggers, 51/51 phone hits, 0 mid-drops):
     *   Phone caller: vl = 2.46..11.5, v12 = 0.86..1.62, b1 chest bass = 3.5..11%
     *   Live Aiden:   vl = 0.75..2.01, v12 = 0.39..0.75, b1 chest bass = 15..26%
     */
    if (mode == 1) {
        /* Wanted Police Radio / Eavesdrop */
        float minFcLr = (g_callSessionBuffers > 0) ? 0.18f : 0.90f;
        int enterRadio = (vRms > 0.005f) && (fcRms < 0.35f) && (vl >= 1.85f) && (v12 >= 0.72f) && (vh >= 1.85f) && (fclr >= minFcLr);
        int keepRadio  = (vRms > 0.0035f) && (vl >= 1.65f) && (v12 >= 0.66f) && (vh >= 1.50f) && (fclr >= 0.18f);
        int strongLive = (vRms > 0.008f) && ((vl < 1.55f) || (v12 < 0.62f) || (vh < 1.45f));

        if (strongLive) {
            g_liveVoiceStreak++;
            if (g_liveVoiceStreak >= 3) g_phoneHoldBuffers = 0;
        } else {
            g_liveVoiceStreak = 0;
            if (enterRadio || (g_phoneHoldBuffers > 0 && keepRadio)) {
                g_phoneHoldBuffers = 36;
                g_callSessionBuffers = 1600; /* 16s active session */
            } else if (g_phoneHoldBuffers > 0) {
                g_phoneHoldBuffers--;
            }
        }
        targetDivert = (g_phoneHoldBuffers > 0) ? 1.0f : 0.0f;
        g_phoneHitStreak = 0;
    } else if (mode == 2) {
        /* Utterance-Locked + 16s Active Call Session incoming phone-call classifier:
         * - Initial call entry requires 60ms steady narrowband voice + center focus (fclr >= 0.85) to reject 3D street noise.
         * - Once a call session is active (16s sliding window), subsequent caller sentences drop fclr to 0.18 so loud
         *   engines/sirens NEVER kick the caller's next sentence back to TV, while keeping strict timbre (vl >= 2.46, v12 >= 0.84)
         *   so Aiden's live replies stay 100% on TV!
         */
        float minFcLr = (g_callSessionBuffers > 0) ? 0.18f : 0.85f;
        int enterPhone = (vRms > 0.0055f) && (fcRms < 0.35f) && (vl >= 2.46f) && (v12 >= 0.84f) && (vh >= 2.10f) && (fclr >= minFcLr);
        int hardLive   = (vRms > 0.008f) && ((vl < 1.72f) || (v12 < 0.67f) || (vh < 1.50f));

        if (g_phoneHoldBuffers > 0) {
            if (hardLive) {
                g_liveVoiceStreak++;
                if (g_liveVoiceStreak >= 11) { /* 110ms undeniable live speaker interrupts */
                    g_phoneHoldBuffers = 0;
                    g_liveVoiceStreak = 0;
                }
            } else {
                g_liveVoiceStreak = 0;
                if (fcRms > 0.0055f) {
                    g_phoneHoldBuffers = 20;
                    g_callSessionBuffers = 1600; /* refresh 16s active call session */
                } else {
                    g_phoneHoldBuffers--;
                }
            }
        } else {
            g_liveVoiceStreak = 0;
            if (enterPhone) {
                if (g_phoneHitStreak < 12) g_phoneHitStreak++;
                if (g_phoneHitStreak >= 6) {
                    g_phoneHoldBuffers = 20;
                    g_callSessionBuffers = 1600;
                }
            } else {
                g_phoneHitStreak = 0;
            }
        }
        targetDivert = (g_phoneHoldBuffers > 0) ? 1.0f : 0.0f;
    } else {
        g_phoneHitStreak = 0;
        g_liveVoiceStreak = 0;
        g_phoneHoldBuffers = 0;
        g_callSessionBuffers = 0;
        g_emaL = g_emaLm = g_emaV = g_emaH = g_emaFc = g_emaLr = 0.0f;
        targetDivert = 0.0f;
    }

    int needModify = (targetDivert > 0.0f || g_divertGain > 0.001f);
    if (!needModify) {
        g_shm->padActive = 0;
        LeaveCriticalSection(&g_cs);
        return g_origSubmitSourceBuffer(pThis, pBuffer, pBufferWMA);
    }

    /* 3. Copy to safe pool buffer, smoothly crossfade FC out of TV and into Shared Memory ring */
    BYTE* dstRaw = AcquirePoolBuffer(pBuffer->AudioBytes);
    if (!dstRaw) {
        LeaveCriticalSection(&g_cs);
        return g_origSubmitSourceBuffer(pThis, pBuffer, pBufferWMA);
    }
    memcpy(dstRaw, pBuffer->pAudioData, pBuffer->AudioBytes);

    float* dstF = (float*)dstRaw;
    int16_t* dstS = (int16_t*)dstRaw;
    const float rampStep = 1.0f / (float)(g_trackedRate / 250u); /* ~4ms smooth click-free ramp */
    uint32_t wp = g_shm->writePos;

    for (uint32_t i = 0; i < frames; i++) {
        if (g_divertGain < targetDivert) {
            g_divertGain += rampStep;
            if (g_divertGain > targetDivert) g_divertGain = targetDivert;
        } else if (g_divertGain > targetDivert) {
            g_divertGain -= rampStep;
            if (g_divertGain < targetDivert) g_divertGain = targetDivert;
        }

        float fc = isFloat32 ? dstF[i * 6u + 2u] : (dstS[i * 6u + 2u] * (1.0f / 32768.0f));
        float toPad = fc * g_divertGain;
        float toTv  = fc * (1.0f - g_divertGain);

        g_shm->ring[wp & RING_MASK] = toPad;
        wp++;

        if (isFloat32) {
            dstF[i * 6u + 2u] = toTv;
        } else {
            float scaled = toTv * 32768.0f;
            if (scaled > 32767.0f) scaled = 32767.0f;
            if (scaled < -32768.0f) scaled = -32768.0f;
            dstS[i * 6u + 2u] = (int16_t)scaled;
        }
    }

    MemoryBarrier();
    g_shm->writePos = wp;
    g_shm->padActive = (g_divertGain > 0.05f) ? 1u : 0u;

    XA2_BUFFER modBuf = *pBuffer;
    modBuf.pAudioData = dstRaw;

    LeaveCriticalSection(&g_cs);
    return g_origSubmitSourceBuffer(pThis, &modBuf, pBufferWMA);
}

static HRESULT STDMETHODCALLTYPE Hook_CreateSourceVoice(
    void* pThis,
    void** ppSourceVoice,
    const WAVEFORMATEX* pSourceFormat,
    UINT32 Flags,
    float MaxFrequencyRatio,
    void* pCallback,
    const void* pSendList,
    const void* pEffectChain)
{
    HRESULT hr = g_origCreateSourceVoice(
        pThis, ppSourceVoice, pSourceFormat, Flags, MaxFrequencyRatio, pCallback, pSendList, pEffectChain);

    if (SUCCEEDED(hr) && ppSourceVoice && *ppSourceVoice && pSourceFormat) {
        uint16_t tag = ExtractEffectiveFormatTag(pSourceFormat);
        LogMsg("CreateSourceVoice: ptr=%p ch=%u sr=%u bits=%u tag=%u (rawTag=%u)",
               *ppSourceVoice, pSourceFormat->nChannels, pSourceFormat->nSamplesPerSec,
               pSourceFormat->wBitsPerSample, tag, pSourceFormat->wFormatTag);

        if (pSourceFormat->nChannels == 6) {
            g_trackedVoice = *ppSourceVoice;
            g_trackedChannels = pSourceFormat->nChannels;
            g_trackedRate = pSourceFormat->nSamplesPerSec;
            g_trackedFormatTag = tag;
            g_trackedBits = pSourceFormat->wBitsPerSample;
            InitFilterCoefs(g_trackedRate);

            if (g_shm) {
                g_shm->sampleRate = g_trackedRate;
                g_shm->channels = g_trackedChannels;
                g_shm->formatTag = g_trackedFormatTag;
                g_shm->bitsPerSample = g_trackedBits;
            }

            int ok = PatchVtableSlot(*ppSourceVoice, 21, (void*)Hook_SubmitSourceBuffer, (void**)&g_origSubmitSourceBuffer);
            LogMsg("Hooked IXAudio2SourceVoice::SubmitSourceBuffer (slot 21): ok=%d orig=%p",
                   ok, (void*)g_origSubmitSourceBuffer);
        }
    }
    return hr;
}

static DWORD WINAPI InitThread(LPVOID param) {
    (void)param;
    /* Let WDForceStereo.asi install its hooks first so we chain cleanly on top of it */
    Sleep(250);

    LogMsg("============================================================");
    LogMsg("zDS5AudioRouter v1.0 starting...");

    g_hShm = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, sizeof(DS5AudioShm), SHM_NAME);
    if (g_hShm) {
        int alreadyExisted = (GetLastError() == ERROR_ALREADY_EXISTS);
        g_shm = (DS5AudioShm*)MapViewOfFile(g_hShm, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(DS5AudioShm));
        if (g_shm) {
            if (!alreadyExisted || g_shm->magic != SHM_MAGIC) {
                memset(g_shm, 0, sizeof(DS5AudioShm));
                g_shm->magic = SHM_MAGIC;
                g_shm->version = SHM_VERSION;
            }
            LogMsg("Shared memory '%s' ready (existed=%d, size=%u).", SHM_NAME, alreadyExisted, (unsigned)sizeof(DS5AudioShm));
        }
    } else {
        LogMsg("CreateFileMappingA failed: err=%lu", GetLastError());
    }

    HRESULT hrCo = CoInitializeEx(NULL, COINIT_MULTITHREADED);
    void* pXA2 = NULL;
    HRESULT hr = CoCreateInstance(&CLSID_XA27, NULL, CLSCTX_INPROC_SERVER, &IID_IXA27, &pXA2);
    LogMsg("XAudio2 2.7 probe CoCreateInstance: hr=0x%08lX ptr=%p", (unsigned long)hr, pXA2);

    if (SUCCEEDED(hr) && pXA2) {
        int ok = PatchVtableSlot(pXA2, 8, (void*)Hook_CreateSourceVoice, (void**)&g_origCreateSourceVoice);
        LogMsg("Hooked IXAudio2::CreateSourceVoice (slot 8): ok=%d orig=%p",
               ok, (void*)g_origCreateSourceVoice);

        /* Release probe instance via IUnknown::Release (slot 2) */
        void** vtbl = *(void***)pXA2;
        ((PFN_Release)vtbl[2])(pXA2);
    }

    if (SUCCEEDED(hrCo)) CoUninitialize();
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE hinstDLL, DWORD fdwReason, LPVOID lpReserved) {
    (void)lpReserved;
    if (fdwReason == DLL_PROCESS_ATTACH) {
        g_hSelf = hinstDLL;
        DisableThreadLibraryCalls(hinstDLL);
        InitializeCriticalSection(&g_cs);
        HANDLE ht = CreateThread(NULL, 0, InitThread, NULL, 0, NULL);
        if (ht) CloseHandle(ht);
    }
    return TRUE;
}
