// Import-free x86 adapter for libdeflate. The launcher maps the PE sections
// into the suspended client. Only the stock asset inflater call is diverted.
#include <stddef.h>
#include "libdeflate.h"

typedef unsigned char Byte;
typedef unsigned int UInt;

#pragma function(memcpy, memset)

void * __cdecl memcpy(void *destination, const void *source, size_t size) {
    return ((void *(__cdecl *)(void *, const void *, size_t))0x773610)(
        destination, source, size);
}

void * __cdecl memset(void *destination, int value, size_t size) {
    return ((void *(__cdecl *)(void *, int, size_t))0x773ae0)(destination, value, size);
}

void * __cdecl malloc(size_t size) {
    return ((void *(__cdecl *)(size_t))0x769b30)(size);
}

void __cdecl free(void *pointer) {
    ((void (__cdecl *)(void *))0x769b50)(pointer);
}

// MSVC lowers variable 64-bit right shifts on x86 to this helper. Its
// operands are EDX:EAX and CL, with the result in EDX:EAX.
__declspec(naked) void __cdecl _aullshr(void) {
    __asm {
        cmp cl, 64
        jae zero
        cmp cl, 32
        jae upper
        shrd eax, edx, cl
        shr edx, cl
        ret
    upper:
        mov eax, edx
        xor edx, edx
        and cl, 31
        shr eax, cl
        ret
    zero:
        xor eax, eax
        xor edx, edx
        ret
    }
}

static struct libdeflate_decompressor *decoder;

__declspec(dllexport) int __cdecl Decode(Byte *output, UInt *outputSize, const Byte *input, UInt inputSize) {
    if (!output || !outputSize || !input || !inputSize)
        return 1;
    const UInt out = (UInt)output;
    const UInt in = (UInt)input;
    if (out <= in ? in - out < *outputSize : out - in < inputSize)
        return 1;
    if (!decoder)
        decoder = libdeflate_alloc_decompressor();
    if (!decoder)
        return 1;
    size_t actual;
    if (libdeflate_zlib_decompress(decoder, input, inputSize, output, *outputSize, &actual)
        != LIBDEFLATE_SUCCESS)
        return 1;
    *outputSize = (UInt)actual;
    return 0;
}
