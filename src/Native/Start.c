// Where the native build starts (HikariHopper.csproj), before .NET: its runtime ends the process on a CPU without the
// instructions the app is compiled for, and a windowed app has nowhere to say why. Compiled without them, and without
// the C headers, which the build has no path to.

typedef unsigned short wchar_t;

__declspec(dllimport) int __stdcall MessageBoxW(void *owner, const wchar_t *text, const wchar_t *caption, unsigned int type);
__declspec(dllimport) wchar_t *__stdcall GetCommandLineW(void);
__declspec(dllimport) __declspec(noreturn) void __stdcall ExitProcess(unsigned int code);
const wchar_t *__cdecl wcsstr(const wchar_t *text, const wchar_t *sought);
void __cpuidex(int registers[4], int leaf, int subleaf);
unsigned __int64 _xgetbv(unsigned int index);
#pragma intrinsic(__cpuidex, _xgetbv)

int wmainCRTStartup(void);

// x86-64-v3, as IlcInstructionSet has it. The registers are EAX, EBX, ECX and EDX.
static int Supported(void)
{
    const int level1 = 1 << 12 | 1 << 22 | 1 << 27 | 1 << 28 | 1 << 29; // FMA, MOVBE, OSXSAVE, AVX, F16C
    const int level7 = 1 << 3 | 1 << 5 | 1 << 8; // BMI1, AVX2, BMI2
    const int extended = 1 << 5; // LZCNT
    int registers[4];
    __cpuidex(registers, 0, 0);
    if (registers[0] < 7)
        return 0;
    __cpuidex(registers, 1, 0);
    // And Windows keeps the wide registers.
    if ((registers[2] & level1) != level1 || (_xgetbv(0) & 6) != 6)
        return 0;
    __cpuidex(registers, 7, 0);
    if ((registers[1] & level7) != level7)
        return 0;
    __cpuidex(registers, 0x80000001, 0);
    return (registers[2] & extended) == extended;
}

int HikariStart(void)
{
    if (Supported())
        return wmainCRTStartup();
    // Velopack runs the app as it installs an update, and waits for it: that says nothing.
    if (!wcsstr(GetCommandLineW(), L"--veloapp-"))
        MessageBoxW(0, L"Unsupported CPU: x86-64-v3 (AVX2) required.", L"HikariHopper", 0x10); // MB_ICONERROR
    ExitProcess(1);
}
