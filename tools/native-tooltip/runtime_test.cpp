// Integration checks against a suspended baseline client; no game code runs.
#include "../../apps/launcher/native/btui-ingame/src/tooltip_patch_win.h"
#include <iostream>
#include <string>

struct Child {
    PROCESS_INFORMATION process{};
    explicit Child(const wchar_t* file) {
        STARTUPINFOW startup{};startup.cb=sizeof(startup);
        std::wstring command=L"\""+std::wstring(file)+L"\"";
        if(!CreateProcessW(file,command.data(),nullptr,nullptr,FALSE,
            CREATE_SUSPENDED|CREATE_NO_WINDOW,nullptr,nullptr,&startup,&process))
            throw "CreateProcessW failed";
    }
    ~Child() {
        TerminateProcess(process.hProcess,0);
        CloseHandle(process.hThread);CloseHandle(process.hProcess);
    }
};
static void require(bool value) {if(!value)throw "Runtime patch assertion failed";}
int wmain(int argc,wchar_t** argv) {
    if(argc!=2)return 2;
    try {
        {
            Child child(argv[1]);auto process=child.process.hProcess;
            require(bt_tooltips::apply_startup(process));
            for(const auto& hook:bt_tooltips::hooks)
                require(bt_tooltips::matches(process,hook.address,bt_tooltips::decode(hook.replacement)));
            for(const auto& section:bt_tooltips::sections) {
                require(bt_tooltips::matches(process,bt_tooltips::base+section.rva,bt_tooltips::decode(section.hex)));
                MEMORY_BASIC_INFORMATION info{};
                require(VirtualQueryEx(process,reinterpret_cast<void*>(bt_tooltips::base+section.rva),&info,sizeof(info))!=0);
                require(info.Protect==section.protection);
            }
            require(!bt_tooltips::apply_startup(process));
        }
        {
            Child child(argv[1]);auto process=child.process.hProcess;
            require(VirtualAllocEx(process,reinterpret_cast<void*>(bt_tooltips::base),bt_tooltips::image_size,
                MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE)!=nullptr);
            require(!bt_tooltips::apply_startup(process));
            for(const auto& hook:bt_tooltips::hooks)
                require(bt_tooltips::matches(process,hook.address,bt_tooltips::decode(hook.expected)));
        }
        {
            Child child(argv[1]);auto process=child.process.hProcess;
            const auto& hook=bt_tooltips::hooks[0];DWORD old{};
            require(VirtualProtectEx(process,reinterpret_cast<void*>(hook.address),1,PAGE_EXECUTE_READWRITE,&old)!=0);
            require(bt_tooltips::write(process,hook.address,{0xcc}));
            require(!bt_tooltips::apply_startup(process));
            MEMORY_BASIC_INFORMATION info{};
            require(VirtualQueryEx(process,reinterpret_cast<void*>(bt_tooltips::base),&info,sizeof(info))!=0);
            require(info.State==MEM_FREE);
        }
        std::cout<<"PASS: suspended-client injection, section protections, duplicate rejection, address collision, incompatible bytes\n";
    } catch(const char* error) {std::cerr<<error<<"\n";return 1;}
    return 0;
}
