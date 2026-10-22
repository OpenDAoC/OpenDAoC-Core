#pragma once

// Bounded companion protocols: price v1, description v2, and item stats v3.
// Never pass these subjects to stock delve parsers. Prices cover a whole stack.
namespace bttip {
struct Price {
    unsigned int nonce, slot, status, count, money[5];
};
struct ItemInfo {
    Price price;
    bool truncated;
    char description[601];
    bool statsTruncated;
    char stats[601];
};
inline unsigned int Utf8(const char* text,unsigned int length,unsigned int& codepoint) {
    if(!length)return 0;
    unsigned int first=static_cast<unsigned char>(text[0]),count=1,minimum=0;
    if(first<128) {codepoint=first;return 1;}
    if(first>=0xc2&&first<=0xdf) {count=2;codepoint=first&31;minimum=0x80;}
    else if(first>=0xe0&&first<=0xef) {count=3;codepoint=first&15;minimum=0x800;}
    else if(first>=0xf0&&first<=0xf4) {count=4;codepoint=first&7;minimum=0x10000;}
    else return 0;
    if(count>length)return 0;
    for(unsigned int i=1;i<count;++i) {
      unsigned int next=static_cast<unsigned char>(text[i]);
      if((next&0xc0)!=0x80)return 0;
      codepoint=(codepoint<<6)|(next&63);
    }
    if(codepoint<minimum||codepoint>0x10ffff||(codepoint>=0xd800&&codepoint<=0xdfff))return 0;
    return count;
}
inline bool InfoPrefix(const char* data,unsigned int size) {
    const char prefix[]="(BTItemInfo2 ";
    if(size<sizeof(prefix)-1)return false;
    for(unsigned int i=0;i<sizeof(prefix)-1;++i) {
      if(i==11&&(data[i]=='2'||data[i]=='3'))continue;
      if(data[i]!=prefix[i])return false;
    }
    return true;
}
inline int Hex(char c) {
    if(c>='0'&&c<='9')return c-'0';
    if(c>='A'&&c<='F')return c-'A'+10;
    if(c>='a'&&c<='f')return c-'a'+10;
    return -1;
}
inline bool ReadHexText(const char* data,unsigned int size,unsigned int& pos,
                       char* text,unsigned int limit,char end) {
    unsigned int bytes=0;
    if(pos<size&&data[pos]=='-')++pos;
    else {
      while(pos<size&&data[pos]!=end) {
        if(bytes==limit||pos+1>=size)return false;
        int high=Hex(data[pos++]),low=Hex(data[pos++]);
        if(high<0||low<0)return false;
        text[bytes++]=static_cast<char>((high<<4)|low);
      }
      if(!bytes)return false;
    }
    if(pos>=size||data[pos++]!=end)return false;
    for(unsigned int i=0;i<bytes;) {
      unsigned int codepoint=0,count=Utf8(text+i,bytes-i,codepoint);
      if(!count)return false;
      if(!codepoint)text[i]=' ';
      i+=count;
    }
    text[bytes]=0;return true;
}
inline bool ParseInfo(const char* data,unsigned int size,ItemInfo& out) {
    if(!InfoPrefix(data,size))return false;
    bool version3=data[11]=='3';
    if(size>(version3?2048U:1400U))return false;
    unsigned int values[10]={},pos=13;
    for(int field=0;field<10;++field) {
      unsigned int value=0,digits=0;
      while(pos<size&&data[pos]>='0'&&data[pos]<='9') {
        unsigned int digit=static_cast<unsigned int>(data[pos++]-'0');
        if(value>429496729U||(value==429496729U&&digit>5))return false;
        value=value*10+digit;if(++digits>10)return false;
      }
      if(!digits||pos>=size||data[pos++]!=' ')return false;
      values[field]=value;
    }
    if(!values[0]||values[1]>79||values[2]>4||values[3]>2147483647U
       ||values[4]>922337203U||values[5]>=1000||values[6]>=1000
       ||values[7]>=100||values[8]>=100||values[9]>1)return false;
    if(!ReadHexText(data,size,pos,out.description,version3?300:600,version3?' ':')'))return false;
    out.stats[0]=0;out.statsTruncated=false;
    if(version3) {
      if(pos+1>=size||(data[pos]!='0'&&data[pos]!='1')||data[pos+1]!=' ')return false;
      out.statsTruncated=data[pos]=='1';pos+=2;
      if(!ReadHexText(data,size,pos,out.stats,600,')'))return false;
    }
    if(pos!=size&&!(pos+1==size&&data[pos]==0))return false;
    out.truncated=values[9]!=0;
    out.price.nonce=values[0];out.price.slot=values[1];out.price.status=values[2];out.price.count=values[3];
    for(int i=0;i<5;++i)out.price.money[i]=values[i+4];
    return true;
}
inline bool PricePrefix(const char* data,unsigned int size) {
    const char prefix[]="(BTItemPrice1 ";
    if(size<sizeof(prefix)-1)return false;
    for(unsigned int i=0;i<sizeof(prefix)-1;++i)if(data[i]!=prefix[i])return false;
    return true;
}
inline bool ParsePrice(const char* data,unsigned int size,Price& out) {
    if(!PricePrefix(data,size)||size>192)return false;
    unsigned int values[9]={},pos=14;
    for(int field=0;field<9;++field) {
      unsigned int value=0,digits=0;
      while(pos<size && data[pos]>='0' && data[pos]<='9') {
        unsigned int digit=static_cast<unsigned int>(data[pos++]-'0');
        if(value>429496729U||(value==429496729U&&digit>5))return false;
        value=value*10+digit;if(++digits>10)return false;
      }
      if(!digits||pos>=size||data[pos++]!=(field==8?')':' '))return false;
      values[field]=value;
    }
    // SendDelveInfo may include one terminal NUL, never arbitrary trailing text.
    if(pos!=size && !(pos+1==size&&data[pos]==0))return false;
    if(!values[0]||values[1]>79||values[2]>4||values[3]>2147483647U
       ||values[4]>922337203U||values[5]>=1000||values[6]>=1000
       ||values[7]>=100||values[8]>=100)return false;
    out.nonce=values[0];out.slot=values[1];out.status=values[2];out.count=values[3];
    for(int i=0;i<5;++i)out.money[i]=values[i+4];
    return true;
}
}
