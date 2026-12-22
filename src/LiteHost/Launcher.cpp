// Framework-dependent .NET single-file host for Windows x64.
// Both interactive NSIS checks and normal startup use the same resolver and UI.
#define WIN32_LEAN_AND_MEAN
#define NETHOST_USE_AS_STATIC
#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <objbase.h>
#include <nethost.h>
#include <hostfxr.h>
#include <wchar.h>

namespace
{
    // The .NET SDK's CreateAppHost and GenerateBundle tasks fill in these two fields.
    // The marker is the SDK single-file signature following the 64-bit header offset.
    volatile char managedName[1025] = "c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2";
    volatile struct BundleMarker { int64_t offset; unsigned char signature[32]; } bundle =
    {
        0, { 0x8b,0x12,0x02,0xb9,0x6a,0x61,0x20,0x38,0x72,0x7b,0x93,0x02,0x14,0xd7,0xa0,0x32,
             0x13,0xf5,0xb9,0xe6,0xef,0xae,0x33,0x18,0xee,0x3b,0x2d,0xce,0x24,0xb3,0x6a,0xae }
    };

    constexpr wchar_t download[] = L"https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0";
    constexpr wchar_t title[] = L"YL-Explorer · 月离文件管理器（轻量版）";
    constexpr int openDownload = 101, retry = 102;
    constexpr int missing = static_cast<int>(0x80008096); // FrameworkMissingFailure
    constexpr int brokenBundle = static_cast<int>(0x8000809f);
    constexpr size_t capacity = 32768;
    wchar_t host[capacity], app[capacity], fxr[capacity], root[capacity];

    HRESULT CALLBACK dialogEvent(HWND hwnd, UINT message, WPARAM button, LPARAM, LONG_PTR)
    {
        if (message == TDN_BUTTON_CLICKED && button == openDownload)
        {
            HRESULT apartment = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
            auto result = ShellExecuteW(hwnd, L"open", download, nullptr, nullptr, SW_SHOWNORMAL);
            if (SUCCEEDED(apartment)) CoUninitialize();
            if (reinterpret_cast<INT_PTR>(result) <= 32)
                SendMessageW(hwnd, TDM_SET_ELEMENT_TEXT, TDE_CONTENT,
                    reinterpret_cast<LPARAM>(L"无法打开浏览器。请手动访问微软下载页：\n" L"https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0"));
            return S_FALSE; // keep the dialog open while the user installs .NET
        }
        return S_OK;
    }

    bool askForRuntime(bool installing, bool tried)
    {
        TASKDIALOG_BUTTON buttons[] = {
            { openDownload, L"前往微软下载\n.NET 桌面运行时 · Windows x64" },
            { retry, L"重新检测" },
            { IDCANCEL, L"取消" }
        };
        TASKDIALOGCONFIG config{ sizeof(config) };
        config.dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_USE_COMMAND_LINKS;
        config.pszWindowTitle = title;
        config.pszMainInstruction = tried ? L"仍未检测到可用的 .NET 10 桌面运行时" : L"需要 .NET 10 桌面运行时";
        config.pszContent = L"在微软下载页找到「.NET 桌面运行时」，选择 Windows x64 安装程序。\n下载后运行安装程序，再回到这里选择「重新检测」。";
        config.pszFooter = installing ? L"取消将退出安装，原程序保持不变。" : L"已安装过？请确认安装的是 64 位桌面运行时，或尝试修复安装。";
        HICON icon = nullptr;
        if (ExtractIconExW(host, 0, &icon, nullptr, 1) == 1 && icon)
        {
            config.dwFlags |= TDF_USE_HICON_MAIN;
            config.hMainIcon = icon;
        }
        config.cButtons = ARRAYSIZE(buttons);
        config.pButtons = buttons;
        config.nDefaultButton = tried ? retry : openDownload;
        config.pfCallback = dialogEvent;
        config.cxWidth = 284;
        int result = IDCANCEL;
        auto hr = TaskDialogIndirect(&config, &result, nullptr, nullptr);
        if (icon) DestroyIcon(icon);
        return SUCCEEDED(hr) && result == retry;
    }

    bool initializePaths()
    {
        DWORD length = GetModuleFileNameW(nullptr, host, static_cast<DWORD>(capacity));
        if (!length || length == capacity || bundle.offset <= 0) return false;
        wcscpy_s(app, host);
        wchar_t* name = wcsrchr(app, L'\\');
        if (!name) return false;
        ++name;
        return MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, const_cast<const char*>(managedName),
            -1, name, static_cast<int>(capacity - (name - app))) > 0;
    }

    int run(int argc, wchar_t** argv)
    {
        size_t length = capacity;
        // Global SDK resolution, including DOTNET_ROOT_X64. Never probe the EXE folder for a host DLL.
        if (get_hostfxr_path(fxr, &length, nullptr) != 0) return missing;
        wcscpy_s(root, fxr);
        // <dotnet root>\host\fxr\<version>\hostfxr.dll
        for (int i = 0; i < 4; ++i)
        {
            auto end = wcsrchr(root, L'\\');
            if (!end) return missing;
            *end = 0;
        }
        HMODULE library = LoadLibraryExW(fxr, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!library) return missing;
        auto start = reinterpret_cast<hostfxr_main_bundle_startupinfo_fn>(GetProcAddress(library, "hostfxr_main_bundle_startupinfo"));
        int rc = start ? start(argc, const_cast<const wchar_t**>(argv), host, root, app, bundle.offset) : missing;
        FreeLibrary(library);
        return rc;
    }
}

int wmain(int argc, wchar_t** argv)
{
    bool installing = argc == 2 && wcscmp(argv[1], L"--check-runtime-ui") == 0;
    bool silent = (argc >= 2 && (wcsncmp(argv[1], L"--quicker-", 10) == 0 ||
        wcscmp(argv[1], L"--check-instance") == 0)) ||
        (argc == 2 && (wcscmp(argv[1], L"--check-runtime") == 0 ||
        wcscmp(argv[1], L"--restore-explorer-if-current") == 0));
    bool tried = false;
    for (;;)
    {
        int result = initializePaths() ? run(argc, argv) : brokenBundle;
        if (result >= 0 || silent) return result;
        if (result != missing && result != static_cast<int>(0x80008083) && result != static_cast<int>(0x80008082))
        {
            MessageBoxW(nullptr, L"无法启动月离文件管理器。请检查程序文件是否完整，再重新下载或安装。", title, MB_ICONERROR);
            return result;
        }
        if (!askForRuntime(installing, tried)) return ERROR_INSTALL_USEREXIT;
        tried = true;
    }
}
