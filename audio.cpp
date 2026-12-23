#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <wrl.h>
using namespace Microsoft::WRL;
struct Activation:RuntimeClass<RuntimeClassFlags<ClassicCom>,IActivateAudioInterfaceCompletionHandler,FtmBase>{
 HANDLE done=CreateEvent(nullptr,0,0,nullptr);
 ~Activation(){CloseHandle(done);}
 HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation*) override {SetEvent(done);return S_OK;}
};
#define CHECK(x) { HRESULT hr=(x); if(FAILED(hr)) return hr; }
extern "C" __declspec(dllexport) HRESULT listenToPid(DWORD pid,int (*send)(short*,int)){
 CoInitializeEx(nullptr,COINIT_MULTITHREADED);
 AUDIOCLIENT_ACTIVATION_PARAMS a={};a.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
 a.ProcessLoopbackParams.TargetProcessId=pid;
 a.ProcessLoopbackParams.ProcessLoopbackMode=PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
 PROPVARIANT pv={};pv.vt=VT_BLOB;pv.blob.cbSize=sizeof(a);pv.blob.pBlobData=(BYTE*)&a;
 auto cb=Make<Activation>();ComPtr<IActivateAudioInterfaceAsyncOperation> op;
 CHECK(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,__uuidof(IAudioClient),&pv,cb.Get(),&op))
 if(WaitForSingleObject(cb->done,8000)!=WAIT_OBJECT_0)return E_FAIL;
 HRESULT result;ComPtr<IUnknown> u;CHECK(op->GetActivateResult(&result,&u)) CHECK(result)
 ComPtr<IAudioClient> client;CHECK(u.As(&client))
 WAVEFORMATEX fmt={WAVE_FORMAT_PCM,1,16000,32000,2,16,0};
 CHECK(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,200000,0,&fmt,nullptr))
 ComPtr<IAudioCaptureClient> cap;CHECK(client->GetService(IID_PPV_ARGS(&cap)))
 CHECK(client->Start())
 for(;;){
 UINT32 n=0;CHECK(cap->GetNextPacketSize(&n))
 if(!n){Sleep(8);continue;}
 BYTE* b;DWORD flags;
 CHECK(cap->GetBuffer(&b,&n,&flags,nullptr,nullptr))
 int more=send(flags&AUDCLNT_BUFFERFLAGS_SILENT?nullptr:(short*)b,n);
 CHECK(cap->ReleaseBuffer(n))
 if(!more)break;
 }
 return client->Stop();
}
