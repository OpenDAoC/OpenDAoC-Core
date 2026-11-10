// Numbered map sections used by the verified 1.127 zone catalog call sites.
// The engine still reads the original asset and parses all values itself.
typedef unsigned char Byte;

// The stream stores signed byte offsets and a sticky EOF flag.
typedef struct Reader {
    void *vtable;
    int size;
    int position;
    const Byte *data;
    Byte mode;
    Byte eof;
} Reader;

typedef struct Selector {
    Reader *reader;
    Byte name[128];
    Byte found;
    Byte padding[3];
    int offset;
} Selector;

typedef struct Cache {
    volatile long ownerThread;
    const Reader *reader;
    const Byte *data;
    int size;
    int kind;
    int offsets[512];
} Cache;

long _InterlockedCompareExchange(volatile long *, long, long);
#pragma intrinsic(_InterlockedCompareExchange)

typedef long (__stdcall *GetCurrentThreadIdFn)(void);

static __forceinline int Id(const Byte *digits) {
    unsigned int a = digits[0] - '0';
    unsigned int b = digits[1] - '0';
    unsigned int c = digits[2] - '0';
    if (a > 9 || b > 9 || c > 9)
        return -1;
    return a * 100 + b * 10 + c;
}

static __forceinline int IsNewline(Byte value) {
    return value == '\r' || value == '\n';
}

int __fastcall Lookup(Selector *selector, void *unused, const Byte *name, Cache *cache) {
    const long thread = (*(GetCurrentThreadIdFn *)0x79c198)();
    const long owner = _InterlockedCompareExchange(&cache->ownerThread, thread, 0);
    if (owner != 0 && owner != thread)
        return -1;
    const int isZone = name[0] == 'z' && name[1] == 'o' && name[2] == 'n' && name[3] == 'e';
    const int isRegion = name[0] == 'r' && name[1] == 'e' && name[2] == 'g' &&
        name[3] == 'i' && name[4] == 'o' && name[5] == 'n';
    if (!isZone && !isRegion)
        return -1;
    const int prefixLength = isZone ? 4 : 6;
    const int nameLength = prefixLength + 3;
    if (name[nameLength] != 0)
        return -1;
    const int id = Id(name + prefixLength);
    if ((unsigned int)id >= 512)
        return -1;

    Reader *reader = selector->reader;
    if (!reader || !reader->data || reader->size <= 0 || reader->size > 8 * 1024 * 1024)
        return -1;

    const Byte *data = reader->data;
    const int size = reader->size;
    // Every supported caller starts its numbered scan at zero, even if the
    // client allocator has reused both the stream and the backing buffer.
    if (id == 0 || cache->reader != reader || cache->data != data ||
        cache->size != size || cache->kind != prefixLength) {
        for (int i = 0; i < 512; ++i)
            cache->offsets[i] = -1;
        cache->reader = reader;
        cache->data = data;
        cache->size = size;
        cache->kind = prefixLength;

        int cursor = 0;
        while (cursor < size) {
            const int line = cursor;
            while (cursor < size && !IsNewline(data[cursor]))
                ++cursor;
            const int lineSize = cursor - line;
            if (cursor < size && data[cursor] == '\r')
                ++cursor;
            if (cursor < size && data[cursor] == '\n')
                ++cursor;
            if (lineSize < nameLength + 2 || data[line] != '[' || data[line + nameLength + 1] != ']')
                continue;
            const Byte *prefix = data + line + 1;
            int position = 0;
            while (position < prefixLength && (prefix[position] | 0x20) == name[position])
                ++position;
            if (position != prefixLength)
                continue;
            const int current = Id(prefix + prefixLength);
            // Match the original section search, which takes the first match.
            if ((unsigned int)current < 512 && cache->offsets[current] == -1)
                cache->offsets[current] = cursor;
        }
    }

    // Leave the stream exactly where the original selector leaves it.
    selector->name[0] = '[';
    for (int i = 0; i < nameLength; ++i)
        selector->name[i+1] = name[i];
    selector->name[nameLength+1] = ']';
    selector->name[nameLength+2] = 0;
    selector->name[127] = 0;
    const int offset = cache->offsets[id];
    if (offset < 0) {
        reader->position = size;
        reader->eof = 1;
        selector->found = 0;
        return 0;
    }
    reader->position = offset;
    reader->eof = 0;
    selector->found = 1;
    selector->offset = offset;
    return 1;
}
