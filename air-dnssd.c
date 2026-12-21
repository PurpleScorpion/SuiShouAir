// MIT. DNS-SD registration adapter for the Windows build of UxPlay 1.73.7.
// Implements only the local TCP service and TXT functions used by this receiver.
// Windows owns multicast discovery. No service installation or firewall changes.
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <stdint.h>
#include <string.h>
#include <stdio.h>
#include <stdlib.h>

#define API __declspec(dllexport)
typedef struct { unsigned char *p; size_t len; } Txt;
API void TXTRecordCreate(Txt *t, uint16_t size, void *data) {
    (void)size; (void)data;
    t->p=NULL; t->len=0;
}
API void TXTRecordDeallocate(Txt *t){free(t->p); t->p=NULL;t->len=0;}
API uint16_t TXTRecordGetLength(const Txt *t){return (uint16_t)t->len;}
API const void *TXTRecordGetBytesPtr(const Txt *t){return t->p;}
API int TXTRecordSetValue(Txt *t,const char *key,uint8_t size,const void *data){
    size_t k=strlen(key), n=k+1+size;
    if(!k||n>255||(!data&&size)||t->len+n+1>65535)return -65540;
    // Replace previous values (UxPlay updates 'sf' during setup).
    for(size_t i=0;i<t->len;){
        size_t old=t->p[i];
        if(old>k&&t->p[i+1+k]=='='&&!memcmp(t->p+i+1,key,k)){
            memmove(t->p+i,t->p+i+1+old,t->len-i-1-old);
            t->len-=old+1;break;
        }
        i+=old+1;
    }
    unsigned char *p=realloc(t->p,t->len+1+n);
    if(!p)return -65539;
    t->p=p;p+=t->len; *p++=(unsigned char)n;
    memcpy(p,key,k);p[k]='=';
    if(size)memcpy(p+k+1,data,size);
    t->len+=n+1;return 0;
}

// Win10 DNS-SD ABI for compilers whose windns.h predates Windows 10.
typedef void (WINAPI *Completion)(DWORD,void*,void*);
typedef struct {
    ULONG version,index;
    void *instance;
    Completion done;
    void *context;
    HANDLE credentials;
    BOOL unicast;
} Request;
typedef void* (WINAPI *Construct)(LPCWSTR,LPCWSTR,void*,void*,WORD,WORD,WORD,DWORD,LPCWSTR*,LPCWSTR*);
typedef DWORD (WINAPI *Submit)(Request*,void*);
typedef void (WINAPI *FreeInstance)(void*);
typedef struct {
    Request req;
    HANDLE event;
    DWORD result;
    Submit remove;
    FreeInstance release;
} Service;
static void WINAPI complete(DWORD status,void *context,void *instance){
    Service *s=context;
    s->result=status;
    if(instance&&instance!=s->req.instance)s->release(instance);
    SetEvent(s->event);
}
static DWORD submit(Service *s,Submit fn){
    ResetEvent(s->event);
    DWORD result=fn(&s->req,NULL);
    if(result!=9506 /* DNS_REQUEST_PENDING */)return result;
    if(WaitForSingleObject(s->event,9000)!=WAIT_OBJECT_0){
        // Do not free the callback context while a request might still finish.
        fputs("SSM-DNS timeout\n",stderr);fflush(stderr);
        ExitProcess(1460);
    }
    return s->result;
}
static void dispose(Service *s){
    if(s->req.instance)s->release(s->req.instance);
    if(s->event)CloseHandle(s->event);
    free(s);
}
API void DNSServiceRefDeallocate(Service *s){
    if(s){submit(s,s->remove);dispose(s);}
}
API int DNSServiceRegister(Service **out,uint32_t flags,uint32_t iface,
        const char *name,const char *type,const char *domain,const char *host,
        uint16_t port,uint16_t length,const unsigned char *txt,void *cb,void *ctx){
    if(flags||iface||domain||host||cb||ctx||!out||!name||!type||!port||!txt||
       (strcmp(type,"_airplay._tcp")&&strcmp(type,"_raop._tcp")))return -65540;
    *out=NULL;
#ifdef TEST_NO_BROADCAST
    fprintf(stderr,"SSM-DNS %s %u 0\n",type,ntohs(port));fflush(stderr);
    return 0;
#endif
    HMODULE dll=LoadLibraryExW(L"dnsapi.dll",NULL,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!dll)return -65544;
    Construct create=(Construct)(void*)GetProcAddress(dll,"DnsServiceConstructInstance");
    Submit add=(Submit)(void*)GetProcAddress(dll,"DnsServiceRegister");
    Submit remove=(Submit)(void*)GetProcAddress(dll,"DnsServiceDeRegister");
    FreeInstance release=(FreeInstance)(void*)GetProcAddress(dll,"DnsServiceFreeInstance");
    if(!create||!add||!remove||!release)return -65544;
    wchar_t label[128],hostname[256],props[40][256];
    LPCWSTR keys[40],values[40];
    DWORD chars=240,count=0;
    if(!GetComputerNameExW(ComputerNameDnsHostname,hostname,&chars))return -65537;
    wcscat(hostname,L".local");
    char instance[128];
    if(strlen(name)>63)return -65540;
    snprintf(instance,sizeof(instance),"%s.%s.local",name,type);
    if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,instance,-1,label,128))return -65540;
    for(size_t pos=0;pos<length;){
        int n=txt[pos++];
        if(!n||pos+n>length||count>=40)return -65540;
        int used=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,(const char*)txt+pos,n,props[count],255);
        if(!used)return -65540;
        props[count][used]=0;
        wchar_t *eq=wcschr(props[count],L'=');
        if(!eq)return -65540;
        *eq=0;keys[count]=props[count];values[count]=eq+1;count++;pos+=n;
    }
    Service *s=calloc(1,sizeof(*s));
    if(!s)return -65539;
    s->release=release;s->remove=remove;
    s->event=CreateEventW(NULL,TRUE,FALSE,NULL);
    s->req.instance=create(label,hostname,NULL,NULL,ntohs(port),0,0,count,keys,values);
    if(!s->event||!s->req.instance){dispose(s);return -65537;}
    s->req.version=1;s->req.done=complete;s->req.context=s;
    DWORD status=submit(s,add);
    fprintf(stderr,"SSM-DNS %s %u %lu\n",type,ntohs(port),(unsigned long)status);fflush(stderr);
    if(status){dispose(s);return -65537;}
    *out=s;
    return 0;
}
