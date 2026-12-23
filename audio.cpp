#include <windows.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <mmdeviceapi.h>
#include <audiopolicy.h>
#include <tlhelp32.h>
#include <wrl.h>
using namespace Microsoft::WRL;

struct ComScope {
    HRESULT status = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ~ComScope() { if (SUCCEEDED(status)) CoUninitialize(); }
};
struct Activation : RuntimeClass<RuntimeClassFlags<ClassicCom>, IActivateAudioInterfaceCompletionHandler, FtmBase> {
    HANDLE done = CreateEvent(nullptr, FALSE, FALSE, nullptr);
    ~Activation() { if (done) CloseHandle(done); }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation*) override {
        SetEvent(done);
        return S_OK;
    }
};
#define CHECK(x) do { HRESULT hr = (x); if (FAILED(hr)) return hr; } while (0)

// One snapshot across all active playback devices, including non-default outputs.
extern "C" __declspec(dllexport) HRESULT listSources(void (*parent)(DWORD,DWORD), void (*session)(DWORD,int,int)) {
    ComScope scope;
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot != INVALID_HANDLE_VALUE) {
        PROCESSENTRY32W item = {};
        item.dwSize = sizeof(item);
        if (Process32FirstW(snapshot, &item)) {
            do { parent(item.th32ProcessID, item.th32ParentProcessID); } while (Process32NextW(snapshot, &item));
        }
        CloseHandle(snapshot);
    }
    ComPtr<IMMDeviceEnumerator> devices;
    CHECK(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&devices)));
    ComPtr<IMMDeviceCollection> outputs;
    CHECK(devices->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &outputs));
    UINT count = 0;
    CHECK(outputs->GetCount(&count));
    for (UINT i=0; i<count; ++i) {
        ComPtr<IMMDevice> device;
        ComPtr<IAudioSessionManager2> manager;
        ComPtr<IAudioSessionEnumerator> sessions;
        int n=0;
        if (FAILED(outputs->Item(i,&device)) ||
            FAILED(device->Activate(__uuidof(IAudioSessionManager2),CLSCTX_ALL,nullptr,&manager)) ||
            FAILED(manager->GetSessionEnumerator(&sessions)) || FAILED(sessions->GetCount(&n))) continue;
        for (int j=0;j<n;j++) {
            ComPtr<IAudioSessionControl> control;
            ComPtr<IAudioSessionControl2> details;
            ComPtr<ISimpleAudioVolume> volume;
            AudioSessionState state;
            DWORD pid=0;
            if (FAILED(sessions->GetSession(j,&control)) || FAILED(control.As(&details)) ||
                FAILED(details->GetProcessId(&pid)) || !pid || FAILED(control->GetState(&state)) ||
                state==AudioSessionStateExpired) continue;
            BOOL muted=FALSE;
            float level=1;
            if (SUCCEEDED(control.As(&volume))) {
                volume->GetMute(&muted);
                volume->GetMasterVolume(&level);
            }
            session(pid,state==AudioSessionStateActive,muted || level<=0);
        }
    }
    return S_OK;
}

extern "C" __declspec(dllexport) HRESULT listenToPid(DWORD pid, HANDLE stop, HANDLE process, void (*send)(short*,int)) {
    ComScope scope;
    AUDIOCLIENT_ACTIVATION_PARAMS params={};
    params.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    params.ProcessLoopbackParams.TargetProcessId=pid;
    params.ProcessLoopbackParams.ProcessLoopbackMode=PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    PROPVARIANT pv={};
    pv.vt=VT_BLOB;
    pv.blob.cbSize=sizeof(params);
    pv.blob.pBlobData=(BYTE*)&params;
    auto cb=Make<Activation>();
    if (!cb || !cb->done) return E_OUTOFMEMORY;
    ComPtr<IActivateAudioInterfaceAsyncOperation> op;
    CHECK(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,__uuidof(IAudioClient),&pv,cb.Get(),&op));
    HANDLE events[]={stop,process,cb->done};
    DWORD ready=WaitForMultipleObjects(3,events,FALSE,8000);
    if (ready==WAIT_OBJECT_0 || ready==WAIT_OBJECT_0+1) return S_FALSE;
    if (ready!=WAIT_OBJECT_0+2) return E_FAIL;
    HRESULT result;
    ComPtr<IUnknown> unknown;
    CHECK(op->GetActivateResult(&result,&unknown));
    CHECK(result);
    ComPtr<IAudioClient> client;
    CHECK(unknown.As(&client));
    WAVEFORMATEX fmt={WAVE_FORMAT_PCM,1,16000,32000,2,16,0};
    CHECK(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,200000,0,&fmt,nullptr));
    ComPtr<IAudioCaptureClient> cap;
    CHECK(client->GetService(IID_PPV_ARGS(&cap)));
    CHECK(client->Start());
    send(nullptr,0);
    DWORD wait=0;
    while (WaitForMultipleObjects(2,events,FALSE,wait)==WAIT_TIMEOUT) {
        UINT32 n=0;
        CHECK(cap->GetNextPacketSize(&n));
        wait=n?0:8;
        if (!n) continue;
        BYTE* b=nullptr;
        DWORD flags;
        CHECK(cap->GetBuffer(&b,&n,&flags,nullptr,nullptr));
        send(flags&AUDCLNT_BUFFERFLAGS_SILENT?nullptr:(short*)b,n);
        CHECK(cap->ReleaseBuffer(n));
    }
    return client->Stop();
}
