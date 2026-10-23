// Freestanding x86 code embedded in game1127.dll. No imports, CRT or BTUI.
// Native ABIs are tied to SHA256 3dd78dbb...d79833; the installer gates every byte.
#include "item.h"
#include "price_protocol.h"
using bttip::Item;
typedef unsigned int U32;
static_assert(sizeof(void*) == 4, "x86 only");
extern "C" void* __cdecl memset(void*,int,unsigned int);
extern "C" void* __cdecl memcpy(void*,const void*,unsigned int);
#pragma function(memset)
#pragma function(memcpy)
extern "C" void* __cdecl memcpy(void* destination,const void* source,unsigned int size) {
    volatile unsigned char* to=static_cast<volatile unsigned char*>(destination);
    const volatile unsigned char* from=static_cast<const volatile unsigned char*>(source);
    for(unsigned int i=0;i<size;++i)to[i]=from[i];
    return destination;
}
extern "C" void* __cdecl memset(void* destination,int value,unsigned int size) {
    volatile unsigned char* p=static_cast<volatile unsigned char*>(destination);
    for(unsigned int i=0;i<size;++i)p[i]=static_cast<unsigned char>(value);
    return destination;
}
static U32& Word(U32 address) { return *reinterpret_cast<U32*>(address); }
struct Controls { U32 background, text, source; };
static Controls panel;
static Item hovered;
static Item pendingItem;
static char pendingRows[9][128],shortcutSuffix[512];
static U32 buildCaller;
static bool generated, shown;
static char generatedText[4096], rendered[4096];
static char nativeRows[9][128], primaryPrevious[4096];
static char titleColor[32]="{{!color=255,255,255,255}}",description[601];
static bool descriptionTruncated;
static int descriptionLimit=600,lastScreenHeight,lastScreenWidth;
static char itemStats[601];
static bool statsTruncated;
static int statsLimit=600;
static U32 coins[5];
static int coinOffsets[5],coinRowBytes[5],fontHeight,fontStep,fontSpace;
static int coinXOffsets[5],coinPriceRowStart,coinPriceRowEnd;
static bool coinDrawable[5];
static char coinMeasurementText[4096];
static void MeasureFont();
static unsigned short wideText[4096];
static int used;
static U32 originalWidth;
static Item priceItem;
static bttip::Price price;
static U32 priceNonce,lastRequest,lastVisible;
static bool pricePending,priceKnown,havePriceItem,requestSent;
static U32 Ticks() {return reinterpret_cast<U32(__stdcall*)()>(Word(0x79c1a0))();}
extern "C" void InvalidatePrice() {
    pricePending=priceKnown=havePriceItem=false;
    description[0]=0;descriptionTruncated=false;descriptionLimit=600;
    itemStats[0]=0;statsTruncated=false;statsLimit=600;
    for(int i=0;i<5;++i)coinRowBytes[i]=-1;
}

static bool Equal(const char* a, const char* b) {
    for (int i=0;i<4096;++i) { if(a[i]!=b[i]) return false; if(!a[i]) return true; }
    return false;
}
static void Copy(char* to, const char* from, int capacity) {
    int i=0; for(;i<capacity-1 && from[i];++i) to[i]=from[i]; to[i]=0;
}
static bool Same(const Item& a, const Item& b) {
    return a.slot==b.slot && a.model==b.model && a.level==b.level &&
      a.value1==b.value1 && a.value2==b.value2 && a.hand==b.hand &&
      a.packedType==b.packedType && a.condition==b.condition &&
      a.durability==b.durability && a.quality==b.quality &&
      a.bonus==b.bonus && a.bonusLevel==b.bonusLevel && Equal(a.name,b.name);
}
static bool Equipped(int s) { return (s>=10 && s<=13)||(s>=21 && s<=38); }
static int WireSlot(int id) {
    if(id>=0 && id<=3) return id+10;
    if(id>=10 && id<=27) return id+11;
    // This feature is intentionally limited to character equipment/backpack.
    if(id>=40 && id<=79) return id;
    return -1;
}
static bool ReadItem(int slot, Item& item) {
    if(!Equipped(slot) && (slot<40 || slot>79)) return false;
    const U32 base=0xf96fb0+slot*0x1d4;
    if(!*reinterpret_cast<const char*>(base+0x4c)) return false;
    item.slot=slot; item.model=Word(base+4); item.level=Word(base+0x10);
    item.value1=Word(base+0x14); item.value2=Word(base+0x18);
    item.hand=Word(base+0x1c); item.packedType=Word(base+0x20);
    item.condition=Word(base+0x2c); item.durability=Word(base+0x30);
    item.quality=Word(base+0x34); item.bonus=Word(base+0x38); item.bonusLevel=Word(base+0x3c);
    Copy(item.name,reinterpret_cast<const char*>(base+0x4c),65);
    return true;
}
static void Add(const char* s) { while(*s && used<4095) rendered[used++]=*s++; rendered[used]=0; }
static void Unicode(U32 c) {
    char encoded[5]={};
    if(c<128)encoded[0]=static_cast<char>(c);
    else if(c<0x800) {encoded[0]=char(0xc0|(c>>6));encoded[1]=char(0x80|(c&63));}
    else if(c<0x10000) {
      encoded[0]=char(0xe0|(c>>12));encoded[1]=char(0x80|((c>>6)&63));encoded[2]=char(0x80|(c&63));
    } else {
      encoded[0]=char(0xf0|(c>>18));encoded[1]=char(0x80|((c>>12)&63));
      encoded[2]=char(0x80|((c>>6)&63));encoded[3]=char(0x80|(c&63));
    }
    Add(encoded);
}
static void NativeCharacter(unsigned char c) {
    // Native item packets use the client's western code page. The description
    // companion uses UTF-8; normalize both into UTF-8 before native UTF-16 layout.
    const unsigned short cp1252[32]={0x20ac,0x3f,0x201a,0x192,0x201e,0x2026,0x2020,0x2021,
      0x2c6,0x2030,0x160,0x2039,0x152,0x3f,0x17d,0x3f,0x3f,0x2018,0x2019,0x201c,
      0x201d,0x2022,0x2013,0x2014,0x2dc,0x2122,0x161,0x203a,0x153,0x3f,0x17e,0x178};
    Unicode(c>=128&&c<160?cp1252[c-128]:c);
}
static void Number(int value, bool tenth=false) {
    if(value<0) { Add("-"); value=-value; }
    char digits[12]; int count=0; unsigned int v=tenth?value/10:value;
    do {digits[count++]=char('0'+v%10);v/=10;} while(v && count<11);
    while(count && used<4095) rendered[used++]=digits[--count]; rendered[used]=0;
    if(tenth) {Add("."); char last[2]={char('0'+value%10),0};Add(last);}
}
static void Name(const char* s) {
    // Names are data, never native markup or multiline instructions.
    for(int i=0;i<64 && s[i] && used<4095;++i) {
      unsigned char c=static_cast<unsigned char>(s[i]);
      NativeCharacter((c<32 || c=='{' || c=='}')?' ':c);
    } rendered[used]=0;
}
static const char* WHITE="{{!color=235,235,235,255}}";
static const char* GREY="{{!color=170,170,170,255}}";
// Original entry instructions moved here. push/ret preserves the original stack.
extern "C" __declspec(naked) void InitOriginal(const char*,void*) {
    __asm {
 mov eax,079104eh
 push 04d3ef2h
 ret
}
}
extern "C" __declspec(naked) void BuildOriginal(int,int) {
    __asm {
 mov eax,0795581h
 push 04d7789h
 ret
}
}
extern "C" __declspec(naked) void TextOriginal(const char*) {
    __asm {
 mov eax,0792b06h
 push 04d4488h
 ret
}
}
extern "C" __declspec(naked) void DrawOriginal() {
    __asm {
 push esi
 mov esi,dword ptr ds:[0f6c69ch]
 push 04d4269h
 ret
}
}
extern "C" __declspec(naked) void CleanupOriginal() {
    __asm {
 push esi
 push edi
 mov edi,023128b0h
 push 04d42cbh
 ret
}
}
static void Destroy(U32 object,int offset) {
    if(object) reinterpret_cast<void(__thiscall*)(U32,int)>(Word(Word(object)+offset))(object,1);
}
extern "C" void CleanupPanel() {
    for(int i=0;i<5;++i) {Destroy(coins[i],0x4c);coins[i]=0;}
    Destroy(panel.text,0x4c);Destroy(panel.source,0);Destroy(panel.background,0x4c);
    panel.text=panel.source=panel.background=0; generated=shown=false;
    primaryPrevious[0]=0;
    InvalidatePrice();requestSent=false;
}
static U32 CreateCoin(void* resources,const char* name,int id) {
    U32 result=0;int position[2]={0,0};
    __asm {
push esi
mov esi,resources
push 0
lea eax,position
push eax
push id
push name
mov eax,04e31e3h
call eax
mov result,eax
pop esi
    }
    if(result&&!Word(result+0x70)) {Destroy(result,0x4c);return 0;}
    return result;
}
extern "C" __declspec(dllexport) void __cdecl InitHook(const char* font,void* resources) {
    CleanupPanel();
    InitOriginal(font,resources);
    if(!Word(0xf6c69c)||!Word(0xf6c6a0)||!Word(0xf6c6a4)) return;
    originalWidth=Word(Word(0xf6c6a0)+0xc);
    // Only initialization writes these globals. Do not alias native string/vector ownership.
    U32 saved[20];for(int i=0;i<20;++i) saved[i]=Word(0xf6c678+i*4);
    U32 x=Word(0x23128bc),y=Word(0x23128c0);
    // A failed native allocation otherwise leaves a previous handle untouched.
    // Clear ownership slots so partial secondary cleanup cannot delete the primary.
    Word(0xf6c69c)=Word(0xf6c6a0)=Word(0xf6c6a4)=0;
    InitOriginal(font,resources);
    panel.background=Word(0xf6c69c);panel.text=Word(0xf6c6a0);panel.source=Word(0xf6c6a4);
    for(int i=0;i<20;++i) Word(0xf6c678+i*4)=saved[i];
    Word(0x23128bc)=x;Word(0x23128c0)=y;
    if(!panel.background||!panel.text||!panel.source) {CleanupPanel();return;}
    // Base control width drives the native text wrapper; native font and background retained.
    Word(panel.text+0xc)=330;
    generated=shown=false;
    const char* templates[5]={"mithril_decal","platinum_decal","gold_decal","silver_decal","copper_decal"};
    for(int i=0;i<5;++i)coins[i]=CreateCoin(resources,templates[i],0x4250+i);
    MeasureFont();
}
static void CaptureTitleColor(const char* text) {
    Copy(titleColor,"{{!color=255,255,255,255}}",32);
    const char prefix[]="{{!color=";
    for(int i=0;i<9;++i)if(text[i]!=prefix[i])return;
    int pos=9;
    for(int field=0;field<4;++field) {
      int value=0,digits=0;
      while(text[pos]>='0'&&text[pos]<='9') {
        value=value*10+text[pos++]-'0';if(++digits>3||value>255)return;
      }
      if(!digits||text[pos++]!=(field==3?'}':','))return;
    }
    if(text[pos++]!='}'||pos>=32)return;
    for(int i=0;i<pos;++i)titleColor[i]=text[i];titleColor[pos]=0;
}
extern "C" void CaptureBuilt(int rawType,int id,U32 caller) {
    generated=false;buildCaller=caller;
    // Exact inspected raw inventory categories. Unknown classifier fallthrough is not admitted.
    if(rawType!=22 && rawType!=9) return;
    if(!ReadItem(WireSlot(id),pendingItem)) return;
    for(int i=0;i<9;++i) Copy(pendingRows[i],reinterpret_cast<const char*>(0xf6c6cc+i*128),128);
    const char* s=reinterpret_cast<const char*>(Word(0x99e6e8)<16?0x99e6d4:Word(0x99e6d4));
    Copy(generatedText,s,4096);generated=generatedText[0]!=0;
}
extern "C" void CaptureShown(const char* s,U32 caller) {
    shown=generated && s && Equal(s,generatedText);
    shortcutSuffix[0]=0;
    // Only the verified native quickbar path may append cooldown/help text.
    // Other widgets still require an exact match to a captured item build.
    if(generated&&s&&buildCaller==0x4d87ad&&caller==0x4d8868) {
      int prefix=0;while(prefix<4095&&generatedText[prefix]&&s[prefix]==generatedText[prefix])++prefix;
      if(!generatedText[prefix]&&s[prefix]=='\n') {
        const char* suffix=s+prefix;int length=0;
        while(length<512&&suffix[length])++length;
        const char* help="\nShift+Right-click to remove.";int helpLength=0;while(help[helpLength])++helpLength;
        if(length<512&&length>=helpLength&&Equal(suffix+length-helpLength,help)) {
          Copy(shortcutSuffix,suffix,512);shown=true;
        }
      }
    }
    if(shown) {
      hovered=pendingItem;
      for(int i=0;i<9;++i)Copy(nativeRows[i],pendingRows[i],128);
      CaptureTitleColor(generatedText);
    }
    primaryPrevious[0]=0;
    if(Word(0xf6c6a0)) Word(Word(0xf6c6a0)+0xc)=shown?320:originalWidth;
}
extern "C" __declspec(dllexport) __declspec(naked) void BuildHook() {
    __asm {

      push ebp
 mov ebp,esp
      push dword ptr [ebp+12]
push dword ptr [ebp+8]
call BuildOriginal
add esp,8
      pushfd
pushad
      push dword ptr [ebp+4]
      push dword ptr [ebp+12]
push dword ptr [ebp+8]
call CaptureBuilt
add esp,12
      popad
popfd
pop ebp
ret

}
}
extern "C" __declspec(dllexport) __declspec(naked) void TextHook() {
    __asm {

      push ebp
mov ebp,esp
      pushfd
pushad
push dword ptr [ebp+4]
push dword ptr [ebp+8]
call CaptureShown
add esp,8
      popad
popfd
      push dword ptr [ebp+8]
call TextOriginal
add esp,4
pop ebp
ret

}
}
// Native periodic refresh writes the label without calling TextHook. The
// call-site detour preserves its setter ABI and invalidates our layout cache.
static __declspec(naked) void NativeLabelSetter() {
    __asm { push 051a6fdh
            ret }
}
extern "C" __declspec(dllexport) __declspec(naked) void RefreshTextHook() {
    __asm {
      call NativeLabelSetter
      mov byte ptr [primaryPrevious],0
      push 04d4212h
      ret
    }
}

static void SetNativeText(U32 text,U32 bg) {
    int output=0;
    for(int i=0;i<used && output<4093;) {
      U32 codepoint=0,length=bttip::Utf8(rendered+i,used-i,codepoint);
      if(!length) {codepoint='?';length=1;}
      i+=length;
      if(codepoint<=0xffff)wideText[output++]=static_cast<unsigned short>(codepoint);
      else {
        codepoint-=0x10000;wideText[output++]=static_cast<unsigned short>(0xd800+(codepoint>>10));
        wideText[output++]=static_cast<unsigned short>(0xdc00+(codepoint&1023));
      }
    }
    wideText[output]=0;
    __asm {

      push ebx
mov ebx,text
      push 1
push 098b58ch
push offset wideText
      mov eax,051a6fdh
call eax
pop ebx

}
    const bool primary=text==Word(0xf6c6a0);
    const int paddingX=primary?int(Word(0xf6c68c)+Word(0xf6c690)):10;
    const int paddingY=primary?int(Word(0xf6c684)+Word(0xf6c688)):10;
    int dimensions[2]={int(Word(text+0x9c))+paddingX,int(Word(text+0xa0))+paddingY};
    __asm {
push esi
mov esi,bg
lea eax,dimensions
push 1
mov edx,050d3ceh
call edx
pop esi
}
}
static void MeasureFont() {
    used=0;Add("M");SetNativeText(panel.text,panel.background);fontHeight=Word(panel.text+0xa0);
    used=0;Add("M\nM");SetNativeText(panel.text,panel.background);fontStep=int(Word(panel.text+0xa0))-fontHeight;
    used=0;Add("MM");SetNativeText(panel.text,panel.background);int pairWidth=Word(panel.text+0x9c);
    used=0;Add("M M");SetNativeText(panel.text,panel.background);fontSpace=int(Word(panel.text+0x9c))-pairWidth;
    if(fontHeight<1||fontHeight>100||fontStep<1||fontStep>100)fontStep=fontHeight=0;
    if(fontSpace<1||fontSpace>40)fontSpace=0;
}
static void Position(U32 object,int x,int y) {
    int point[2]={x,y};
    reinterpret_cast<void(__thiscall*)(U32,int*)>(Word(Word(object)+0x30))(object,point);
    Word(object+0x28)=point[0];Word(object+0x2c)=point[1];
}
static void Render(U32 object) {
    __asm {
mov ecx,object
mov eax,050d1f7h
call eax
}
}
static bool Starts(const char* text,const char* prefix) {
    while(*prefix) {if(*text++!=*prefix++)return false;}return true;
}
static void RequestPrice(const Item& current) {
    U32 now=Ticks();
    if(!havePriceItem||!Same(priceItem,current)||now-lastVisible>750) {
      InvalidatePrice();priceItem=current;havePriceItem=true;
    }
    lastVisible=now;
    // At most four requests/second, even while rapidly moving across inventory.
    // Refresh the current value every two seconds; never cache across sessions.
    if(requestSent && now-lastRequest<(priceKnown||pricePending?2000U:250U))return;
    pricePending=true;lastRequest=now;requestSent=true;
    if(++priceNonce==0)++priceNonce;
    unsigned char packet[8]={0x42,0x56,
      static_cast<unsigned char>(priceNonce>>24),static_cast<unsigned char>(priceNonce>>16),
      static_cast<unsigned char>(priceNonce>>8),static_cast<unsigned char>(priceNonce),
      0,static_cast<unsigned char>(current.slot)};
    reinterpret_cast<int(__cdecl*)(const void*,int,int,int)>(0x42828e)(packet,0xd8,8,0);
}
extern "C" int ReceivePrice(const char* data,U32 length) {
    bool info=bttip::InfoPrefix(data,length);
    if(!info&&!bttip::PricePrefix(data,length))return 0;
    bttip::ItemInfo incoming={};
    Item current;
    bool valid=info?bttip::ParseInfo(data,length,incoming):bttip::ParsePrice(data,length,incoming.price);
    if(valid&&pricePending&&havePriceItem
       &&incoming.price.nonce==priceNonce&&incoming.price.slot==static_cast<U32>(priceItem.slot)
       &&ReadItem(priceItem.slot,current)&&Same(current,priceItem)) {
      price=incoming.price;pricePending=false;priceKnown=true;
      if(!Equal(description,incoming.description)||descriptionTruncated!=incoming.truncated)descriptionLimit=600;
      Copy(description,incoming.description,601);descriptionTruncated=incoming.truncated;
      if(!Equal(itemStats,incoming.stats)||statsTruncated!=incoming.statsTruncated)statsLimit=600;
      Copy(itemStats,incoming.stats,601);statsTruncated=incoming.statsTruncated;
    }
    return 1; // Malformed private messages are consumed, never parsed by stock code.
}
extern "C" __declspec(dllexport) __declspec(naked) void PriceHook() {
    __asm {
pushfd
pushad
push dword ptr [ebp+018h]
push ebx
call ReceivePrice
add esp,8
test eax,eax
jz ordinary
popad
popfd
push 0410f0ch
ret
ordinary:
popad
popfd
mov esi,ebx
mov eax,05b6e66h
call eax
push 0410c9dh
ret
    }
}
extern "C" __declspec(naked) void InventoryOriginal() {
    __asm {
push 0428ad1h
ret
    }
}
extern "C" __declspec(dllexport) __declspec(naked) void InventoryHook() {
    __asm {
pushfd
pushad
call InvalidatePrice
popad
popfd
mov esi,ebx
call InventoryOriginal
push 0410bb1h
ret
    }
}
static void PriceLine() {
    for(int i=0;i<5;++i)coinRowBytes[i]=-1;
    Add("\n");Add(GREY);Add("Merchant sell value\n");Add(WHITE);
    if(!priceKnown) {Add(GREY);Add("Unavailable");return;}
    switch(price.status) {
      case 0:Add(GREY);Add("Unavailable");return;
      case 2:Add("Cannot be sold");return;
      case 3:Add("Locked - cannot sell");return;
      case 4:Add("No merchant value");return;
    }
    const char* units[5]={"m","p","g","s","c"};
    coinPriceRowStart=used;
    bool any=false;
    for(int i=0;i<5;++i)if(price.money[i]) {
      if(any)Add("  ");
      if(coins[i]&&fontStep&&fontSpace&&Word(coins[i]+0xc)<=64&&Word(coins[i]+0x10)<=static_cast<U32>(fontStep)) {
        coinRowBytes[i]=used;
        int spaces=(int(Word(coins[i]+0xc))+4+fontSpace-1)/fontSpace;
        for(int gap=0;gap<spaces;++gap)Add(" ");
      }
      Number(static_cast<int>(price.money[i]));Add(units[i]);any=true;
    }
    if(!any)Add("0c");
    coinPriceRowEnd=used;
    if(price.count>1) {Add("\nStack of ");Number(static_cast<int>(price.count));Add(" - total value");}
}
// Keep the client's own type, damage, hand restrictions and localized rows.
// Only expand known English abbreviations; unfamiliar/localized text is retained.
static void ReadableRow(const char* row) {
    for(int i=0;row[i] && i<127;) {
      const char* replacement=0;int advance=0;
      if(i==0 || row[i-1]==' ') {
        if(Starts(row+i,"Con: ")) {replacement="Con: ";advance=5;}
        else if(Starts(row+i,"Dur: ")) {replacement="Dur: ";advance=5;}
        else if(Starts(row+i,"Qua: ")) {replacement="Qua: ";advance=5;}
        else if(Starts(row+i,"Bon: ")) {replacement="Bon: ";advance=5;}
        else if(Starts(row+i,"Factor: ")) {replacement="Armour factor: ";advance=8;}
        else if(Starts(row+i,"Absorb: ")) {replacement="Absorption: ";advance=8;}
        else if(Starts(row+i,"Spd: ")) {replacement="Speed: ";advance=5;}
        else if(Starts(row+i,"Dps: ")) {replacement="Damage per second: ";advance=5;}
        else if(Starts(row+i,"Num: ")) {replacement="Count: ";advance=5;}
      }
      if(replacement) {Add(replacement);i+=advance;continue;}
      if(row[i]==' ' && row[i+1]==' ') {
        while(row[i]==' ' && i<127)++i;
        const bool paired=(Starts(row,"Con:")&&Starts(row+i,"Dur:"))
          ||(Starts(row,"Qua:")&&Starts(row+i,"Bon:"));
        Add(paired?"  ":"\n");continue;
      }
      char c[2]={row[i++],0};
      if(c[0]=='{'||c[0]=='}'||static_cast<unsigned char>(c[0])<32)c[0]=' ';
      NativeCharacter(static_cast<unsigned char>(c[0]));
    }
    Add("\n");
}
static void DescriptionLine() {
    if(!description[0])return;
    Add("\n");Add(GREY);
    int i=0;bool shortened=descriptionTruncated;
    while(description[i]) {
      U32 c=0,n=bttip::Utf8(description+i,600-i,c);
      if(!n)break;
      if(i+int(n)>descriptionLimit) {shortened=true;break;}
      i+=n;
      if(c=='\r') {if(description[i]=='\n')++i;c='\n';}
      else if((c<32&&c!='\n')||(c>=127&&c<160)||c=='{'||c=='}')c=' ';
      Unicode(c);
    }
    if(shortened)Add("...\nFull description in item details.");
    Add("\n");Add(WHITE);
}
static void ComposePrimary(const Item& current) {
    used=0;rendered[0]=0;
    Add(titleColor);Name(current.name);Add("\n");Add(WHITE);
    bool conditionGroup=false;
    for(int i=1;i<9;++i) {
      if(!nativeRows[i][0])continue;
      if(!conditionGroup&&(Starts(nativeRows[i],"Con:")||Starts(nativeRows[i],"Qua:"))) {
        Add("\n");conditionGroup=true;
      }
      ReadableRow(nativeRows[i]);
    }
    if(shortcutSuffix[0]) {Add(GREY);Add(shortcutSuffix);Add("\n");Add(WHITE);}
    if(itemStats[0]||statsTruncated) {
      Add("\n");Add(GREY);Add("Stats\n");Add(WHITE);
      int length=0;while(itemStats[length]&&length<600)++length;
      int end=length;bool shortened=statsTruncated;
      if(end>statsLimit) {
        end=statsLimit;while(end>0&&itemStats[end-1]!='\n')--end;
        shortened=true;
      }
      for(int i=0;i<end;) {
        U32 c=0,n=bttip::Utf8(itemStats+i,end-i,c);if(!n)break;i+=n;
        if(c=='\r') {if(itemStats[i]=='\n')++i;c='\n';}
        else if((c<32&&c!='\n')||(c>=127&&c<160)||c=='{'||c=='}')c=' ';
        Unicode(c);
      }
      if(end&&itemStats[end-1]!='\n')Add("\n");
      if(shortened) {Add(GREY);Add("More stats in item details.\n");Add(WHITE);}
    }
    DescriptionLine();PriceLine();
}
static void MeasureCoins(U32 text,U32 bg) {
    // Measure the isolated currency row for horizontal positions: a preceding
    // item-description line may be wider, making the full tooltip width useless.
    // A trailing M retains the spaces reserved for icons during native layout.
    int length=used;
    Copy(coinMeasurementText,rendered,4096);
    for(int i=0;i<5;++i)coinDrawable[i]=false;
    bool any=false;
    for(int i=0;i<5;++i)if(coinRowBytes[i]>=0)any=true;
    if(!any)return;
    used=0;Add("M");SetNativeText(text,bg);
    int markerWidth=int(Word(text+0x9c));
    used=0;
    for(int p=coinPriceRowStart;p<coinPriceRowEnd&&used<4095;++p)rendered[used++]=coinMeasurementText[p];
    rendered[used]=0;SetNativeText(text,bg);
    // Unusual fonts/skins can wrap even an abbreviated row. Keep its readable
    // currency suffixes, but omit icons rather than guessing wrapped positions.
    bool singleLine=int(Word(text+0xa0))==fontHeight;
    for(int i=0;i<5;++i)if(coinRowBytes[i]>=0) {
      int pos=coinRowBytes[i];
      used=0;
      for(int p=coinPriceRowStart;p<pos&&used<4094;++p)rendered[used++]=coinMeasurementText[p];
      rendered[used]=0;Add("M");SetNativeText(text,bg);
      coinXOffsets[i]=int(Word(text+0x9c))-markerWidth;
      coinDrawable[i]=singleLine&&int(Word(text+0xa0))==fontHeight&&coinXOffsets[i]>=0
        &&coinXOffsets[i]+int(Word(coins[i]+0xc))<=int(Word(text+0xc));
      Copy(rendered,coinMeasurementText,4096);
      rendered[pos]='M';rendered[pos+1]=0;used=pos+1;
      SetNativeText(text,bg);
      coinOffsets[i]=int(Word(text+0xa0))-fontHeight+(fontHeight-int(Word(coins[i]+0x10)))/2;
    }
    Copy(rendered,coinMeasurementText,4096);
    used=length;
}
extern "C" void RefreshPrimary() {
    U32 text=Word(0xf6c6a0),bg=Word(0xf6c69c);
    if(!shown||!text||!bg||!*reinterpret_cast<unsigned char*>(0xf6c6c4)
       ||Word(0xf6c6ac)||*reinterpret_cast<unsigned char*>(0x99dfd2))return;
    Item current;
    if(!ReadItem(hovered.slot,current)||!Same(current,hovered))return;
    RequestPrice(current);
    U32 screen=Word(0x167be58);
    int sw=screen?reinterpret_cast<int(__thiscall*)(U32)>(Word(Word(screen)+0x58))(screen):0;
    int sh=screen?reinterpret_cast<int(__thiscall*)(U32)>(Word(Word(screen)+0x5c))(screen):0;
    if(sh!=lastScreenHeight||sw!=lastScreenWidth) {
      lastScreenHeight=sh;lastScreenWidth=sw;
      descriptionLimit=600;statsLimit=600;primaryPrevious[0]=0;
    }
    int width=320;
    int available=sw-int(Word(0xf6c68c)+Word(0xf6c690))-8;
    if(sw>0&&available<width)width=available>1?available:1;
    if(int(Word(text+0xc))!=width) {Word(text+0xc)=width;primaryPrevious[0]=0;}
    ComposePrimary(current);
    if(!Equal(rendered,primaryPrevious)) {
      SetNativeText(text,bg);
      while(sh>0&&int(Word(bg+0x10))>sh-8&&description[0]&&descriptionLimit>0) {
        descriptionLimit=descriptionLimit>75?descriptionLimit/2:0;
        ComposePrimary(current);SetNativeText(text,bg);
      }
      while(sh>0&&int(Word(bg+0x10))>sh-8&&itemStats[0]&&statsLimit>0) {
        statsLimit=statsLimit>75?statsLimit/2:0;
        ComposePrimary(current);SetNativeText(text,bg);
      }
      MeasureCoins(text,bg);SetNativeText(text,bg);Copy(primaryPrevious,rendered,4096);
    }
    // Retain the active skin's margins, while keeping the resized primary panel
    // inside the viewport.
    if(screen) {
      int x=Word(bg+0x28),y=Word(bg+0x2c),w=Word(bg+0xc),h=Word(bg+0x10);
      int pointerX=int(Word(0x99dfe8));
      // Native placement starts beside the inventory row and can grow downward
      // as server stats arrive. In the lower half, anchor the full tooltip
      // above the pointer instead of extending below the hovered row.
      int pointerY=int(Word(0x99dfec));
      if(pointerY>=sh/2&&pointerY<sh) y=pointerY-h-12;
      if(x+w>sw-4)x=sw-w-4;if(x<4)x=4;
      if(y+h>sh-4)y=sh-h-4;if(y<4)y=4;
      // Stats can widen a tooltip after native placement has chosen its side.
      // Keep the hovered inventory icon (32 pixels around the pointer) clear.
      // Prefer horizontal separation so tall tooltips cannot cover the row.
      const int gap=32;
      if(pointerX>0&&pointerX<sw&&pointerY>0&&pointerY<sh) {
        if(pointerX-w-gap>=4) x=pointerX-w-gap;
        else if(pointerX+gap+w<=sw-4) x=pointerX+gap;
        else if(pointerY-h-gap>=4) y=pointerY-h-gap;
        else if(pointerY+gap+h<=sh-4) y=pointerY+gap;
      }
      Position(bg,x,y);Position(text,x+Word(0xf6c690),y+Word(0xf6c688));
    }
}
extern "C" void DrawCoins() {
    if(!shown||!priceKnown||!*reinterpret_cast<unsigned char*>(0xf6c6c4)
       ||Word(0xf6c6ac)||*reinterpret_cast<unsigned char*>(0x99dfd2))return;
    Item current;
    if(!ReadItem(hovered.slot,current)||!Same(current,hovered))return;
    U32 text=Word(0xf6c6a0);
    if(!text)return;
    for(int i=0;i<5;++i)if(coins[i]&&coinRowBytes[i]>=0&&coinDrawable[i]) {
      Position(coins[i],Word(text+0x28)+coinXOffsets[i],Word(text+0x2c)+coinOffsets[i]);Render(coins[i]);
    }
}
extern "C" __declspec(dllexport) __declspec(naked) void DrawHook() {
    __asm {
pushfd
pushad
call RefreshPrimary
popad
popfd
call DrawOriginal
pushfd
pushad
call DrawCoins
popad
popfd
ret
}
}
extern "C" __declspec(dllexport) __declspec(naked) void CleanupHook() {
    __asm {
pushfd
pushad
call CleanupPanel
popad
popfd
jmp CleanupOriginal
}
}
extern "C" void __cdecl PayloadEntry() {}
