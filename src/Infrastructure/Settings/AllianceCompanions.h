// 同城合报。只暂存已通过原生回读的名字和实收数，不保留游戏对象指针。
typedef struct {
    Word names[27],ruler,person;
    Byte count,length,first,corps,escaped,follow;
    int men,wounds;
} Party;

static int decimal(Word *text,int value) {
    int divisor=1,n=0;
    while (divisor<=value/10) divisor*=10;
    do { text[n++]=(Word)('0'+value/divisor); value%=divisor; divisor/=10; } while (divisor);
    return n;
}

static int cityName(Word *text,Obj city,int id) {
    int i=0;
    for (;i<4;i++) {
        Word ch=W(city,0x12+2*i);
        if (!ch) break;
#ifdef ALLIANCE_STORY
        if (ch==0xfffd) { i=0; break; }
#endif
        if (ch<32 || ch=='^' || ch=='~' || (ch>=0xd800 && ch<=0xdfff)) { i=0; break; }
        text[i]=ch;
    }
    if (i) return i;
    text[0]=L'第'; i=1+decimal(text+1,id); text[i++]=L'城';
    return i;
}

#ifdef ALLIANCE_STORY
// 姓名和地点各自开闭样式，含标签计长。短栏单人最长 5+22+2+1+10+14=54，多人时首名加同行和人数不超过24，长栏 5+27+3+1+22+2+10+14=84。
static void style(Word *text,Word value) {
    text[0]=L'^'; text[1]='0'; text[2]=value;
}
__declspec(noinline) static int wording(Obj root,Party *a,int city,Word *text,int compact) {
    volatile Word *out=text;
    int n=5;
    out[0]=L'败'; out[1]=L'军'; out[2]=L'归'; out[3]=L'途'; out[4]=L'：';
    for(int i=0;i<(compact?a->first:a->length);++i) out[n++]=a->names[i];
    if (compact) {
        if(a->count>1) { out[n++]=L'等'; out[n++]=(Word)('0'+a->count); out[n++]=L'人'; }
        if(a->follow) { if(a->count>1) out[n++]=L'含'; out[n++]=L'同'; out[n++]=L'行'; }
    } else {
        if (a->escaped) { if(a->count>1) out[n++]=L'含'; out[n++]=L'突'; out[n++]=L'围'; }
        out[n++]=L'投';
        style(text+n,'2'); n+=3;
        int m=addName(text+n,P(root,0x148+8*a->ruler));
        if(!m) return 0;
        n+=m; style(text+n,'0'); n+=3;
        out[n++]=L'军';
    }
    out[n++]=L'驻';
    style(text+n,'5'); n+=3; n+=cityName(text+n,CITY(city),city);
    style(text+n,'0'); n+=3;
    out[n++]=L'兵'; n+=decimal(text+n,a->men);
    out[n++]=L'伤'; n+=decimal(text+n,a->wounds);
    out[n]=0; return n;
}
#else
// 短栏 55、长栏 85，含结尾。满名合报时短栏保留首名和人数，长栏保留所有姓名。
__declspec(noinline) static int wording(Obj root,Party *a,int city,Word *text,int compact) {
    volatile Word *out=text;
    out[0]=L'败'; out[1]=L'军'; out[2]=L'归'; out[3]=L'途'; out[4]=L'：';
    int n=5;
    for (int i=0;i<(compact?a->first:a->length);i++) out[n++]=a->names[i];
    if (compact && a->count>1) {
        out[n++]=L'等'; out[n++]=(Word)('0'+a->count); out[n++]=L'人';
    }
    if (!compact && a->escaped) {
        if (a->count>1) out[n++]=L'含';
        out[n++]=L'突'; out[n++]=L'围';
    }
    if (compact && a->follow) {
        if (a->count>1) out[n++]=L'含';
        out[n++]=L'同'; out[n++]=L'行';
    }
    if (!compact) {
        out[n++]=L'投'; out[n++]=L'奔';
        int m=addName(text+n,P(root,0x148+8*a->ruler));
        if (!m) return 0;
        n+=m;
        out[n++]=L'军'; out[n++]=L'，';
    }
    out[n++]=L'驻'; n+=cityName(text+n,CITY(city),city);
    out[n++]=L'，'; out[n++]=L'士'; out[n++]=L'兵'; n+=decimal(text+n,a->men);
    out[n++]=L'，'; out[n++]=L'伤'; out[n++]=L'兵'; n+=decimal(text+n,a->wounds);
    out[n++]=L'。'; out[n]=0;
    return n;
}

#endif
__declspec(noinline) static void announce(Obj root,Party *a,int city) {
    Obj calendar=P(root,0x85130);
    if (!calendar || W(calendar,0x165A)>2000 || !actualTown(root,city) || CITY(city)[0x30]!=a->corps ||
        !reigning(root,forceOf(root,a->corps),a->ruler)) return;
    int slot=(W(calendar,0x165A)+1)%2001;
    Obj log=P(root,0x795B8+8*slot);
    if (!log || P(log,0)!=IMAGE+0x12A0AD0) return;
    Word text[85],brief[55];
    int n=wording(root,a,city,text,0);
    if (!n || n>84 || (n>54 && wording(root,a,city,brief,1)>54)) return;
    Obj manager=((LogManager)(IMAGE+0x160BF0))();
    if (manager!=IMAGE+0x1A37808 || P(manager,0)!=IMAGE+0x128F8D0 || P(IMAGE,0x1FC91C0)!=root) return;
    ((Report)(IMAGE+0x835140))(manager,0,a->corps,0,1,I(calendar,0x450),n>54?brief:text,text,a->person,0,0,0);
}

#ifdef ALLIANCE_STORY
// 固定两组。文字不含外部指针，限定原生可识别的姓名、地点和势力颜色。
static int styled(Word *text,int size) {
    int active=0,blue=0;
    for(int i=0;i<size;i++){
        Word c=text[i];
        if(!c) return blue && !active;
        if(c<32 || c=='~' || c==0xfffd || (c>=0xd800 && c<=0xdfff)) return 0;
        if(c=='^') {
            if(i+2>=size || text[i+1]!='0') return 0;
            i+=2; c=text[i];
            if(active) { if(c!='0') return 0; active=0; }
            else {
                if((c!='2' && c!='5') || i+1>=size || text[i+1]=='^') return 0;
                if(c=='2') blue=1;
                active=1;
            }
        }
    }
    return 0;
}
static int present(Obj root,int id,int force,Uint expected) {
    if(id<1 || id>5200 || !NORMAL(force)) return 0;
    Obj p=P(root,0x148+8*id);
    if(!p || !mapped(root,p) || W(p,0x10)!=id || !SERVING(p) || SPECIAL(p) ||
        forceOf(root,p[0x118])!=force) return 0;
    Word name[16];
    int m=addName(name,p);
    Uint value=0;
    for(int i=0;i<m;i++) value=value*31+name[i];
    return m && value==expected?p[0x118]:0;
}
static void deliverNews(Obj root) {
    volatile Mailbox *box=NEWS;
    Uint end=box->published,seq=box->consumed;
    if(end<seq || end-seq>2) return;
    while(seq<end) {
        Award a;
        volatile Byte *bytes=(volatile Byte*)(box->rows+(seq&1));
        for(Uint i=0;i<sizeof(Award);i++) ((Byte*)&a)[i]=bytes[i];
        ++seq;
        Uint hash=2166136261u;
        for(int i=0;i<424;i++) hash=(hash^((Byte*)&a)[i])*16777619u;
        if(hash!=a.check || a.seq!=seq || a.epoch!=EVENTS->epoch || a.part>2 || a.pad ||
            !styled(a.brief,55) || !styled(a.text,85) || !styled(a.points,55)) continue;
        int corps=present(root,a.person,a.force,a.name);
        if(!corps || (a.partner && !present(root,a.partner,a.force,a.other))) continue;
        Obj calendar=P(root,0x85130);
        if(!calendar || W(calendar,0x165A)>2000) continue;
        int ok=1;
        for(int j=1;j<=(a.part?1:2);j++) {
            Obj log=P(root,0x795B8+8*((W(calendar,0x165A)+j)%2001));
            if(!log || P(log,0)!=IMAGE+0x12A0AD0) ok=0;
        }
        if(!ok) continue;
        Obj manager=((LogManager)(IMAGE+0x160BF0))();
        if(manager!=IMAGE+0x1A37808 || P(manager,0)!=IMAGE+0x128F8D0 || P(IMAGE,0x1FC91C0)!=root) continue;
        for(int j=a.part==2;j<=(a.part!=1);j++) {
            if(a.epoch!=EVENTS->epoch) return;
            ((Report)(IMAGE+0x835140))(manager,0,corps,0,1,I(calendar,0x450),j?a.points:a.brief,j?a.points:a.text,a.person,0,0,0);
        }
    }
    box->consumed=seq;
}
#elif defined(ALLIANCE_NEWS)
// 最多四行。只合报同一批、同一势力、同一事件、同一实增的旧臣。
// 入参全为值，文字和军团均从本局重新取得。出错丢弃消息，不回写奖励。
#define PAIR(a,b) ((Uint)(a)|((Uint)(b)<<16))
#define TWO(a,b) { *(volatile Uint*)(text+n)=PAIR(a,b); n+=2; }
static void deliverNews(Obj root) {
    volatile Mailbox *box=NEWS;
    Uint end=box->published,seq=box->consumed;
    if (end<seq || end-seq>40) return;
    if (end-seq>4) end=seq+4;
    while (seq<end) {
        volatile Award *first=box->rows+seq%40;
        Uint role=first->identity>>4,kind=first->identity&15,actual=first->actual;
        Word text[72];
        int n=0;
        if (kind==1) { TWO(L'故',L'国') TWO(L'雪',L'恨') }
        else if (kind==2) { TWO(L'收',L'复') TWO(L'故',L'城') }
        else if (kind==3) { TWO(L'大',L'仇') TWO(L'得',L'报') }
        else { TWO(L'三',L'事') TWO(L'俱',L'成') }
        text[n++]=L'（';
        if (role==1) TWO(L'主',L'将')
        else if (role==2) TWO(L'助',L'攻')
        else TWO(L'同',L'国')
        TWO(L'）',L'：')
        int corps=0;
        do {
            volatile Award *row=box->rows+seq%40;
            if (row!=first && (role!=3 || !first->batch || row->batch!=first->batch ||
                row->force!=first->force || row->identity!=first->identity || row->actual!=actual)) break;
            int id=row->person;
            Obj p=id>0 && id<=5200?P(root,0x148+8*id):0;
            if (row->seq!=seq+1 || row->epoch!=EVENTS->epoch || !p || !mapped(root,p) ||
                W(p,0x10)!=id || !SERVING(p) || SPECIAL(p) || !NORMAL(row->force) ||
                forceOf(root,p[0x118])!=row->force) break;
            int start=n;
            if (corps) text[n++]=L'、';
            int m=addName(text+n,p);
            Uint hash=0;
            for (int k=0;k<m;k++) hash=hash*31+text[n+k];
            if (!m || hash!=row->name || n+m>32) { n=start; break; }
            if (!corps) corps=p[0x118];
            n+=m; ++seq;
        } while (seq<end);
        if (!corps) ++seq;
        int person=first->person;
        box->consumed=seq;
        if (!corps || role<1 || role>3 || kind<1 || kind>4 || (role==3 && kind<3) || actual>>20) continue;
        if (!actual) { TWO(L'已',L'达') TWO(L'上',L'限') }
        else {
            int i=0;
            for (;i<5;i++) {
                int value=(actual>>(4*i))&15;
                if (value>5) break;
                if ((kind==1 && i>1) || (kind==2 && (i&1))) { if (value) break; continue; }
                text[n++]=L' ';
                text[n++]=(Word)(!i?L'统':i==1?L'武':i==2?L'智':i==3?L'政':L'魅');
                if (value) { text[n++]=L'+'; text[n++]=(Word)('0'+value); }
                else text[n++]=L'满';
            }
            if (i<5) continue;
        }
        text[n]=0;
        Obj calendar=P(root,0x85130);
        if (!calendar || W(calendar,0x165A)>2000) return;
        Obj log=P(root,0x795B8+8*((W(calendar,0x165A)+1)%2001));
        if (!log || P(log,0)!=IMAGE+0x12A0AD0) continue;
        Obj manager=((LogManager)(IMAGE+0x160BF0))();
        if (manager!=IMAGE+0x1A37808 || P(manager,0)!=IMAGE+0x128F8D0 || P(IMAGE,0x1FC91C0)!=root) return;
        ((Report)(IMAGE+0x835140))(manager,0,corps,0,1,I(calendar,0x450),text,text,person,0,0,0);
    }
}
#undef TWO
#undef PAIR
#endif

__declspec(noinline) static void registerArrival(Obj root,Party *a,House *h,Route *r) {
    Obj person=PERSON(r->slot);
#ifdef ALLIANCE_STORY
    Word name[22];
    int length=addName(name+3,person);
    if (!length) return;
    style(name,'2'); style(name+3+length,'0');
    length+=6;
#else
    Word name[16];
    int length=addName(name,person);
    if (!length) return;
#endif
    int corps=person[0x118];
    if (a->count && (a->count==3 || a->length+1+length+(r->follow?4:0)>27 || a->ruler!=h->ruler || a->corps!=corps)) {
        announce(root,a,h->town);
        a->count=0;
    }
    if (!a->count) {
        a->length=0; a->first=(Byte)length; a->corps=(Byte)corps;
        a->ruler=(Word)h->ruler; a->person=W(person,0x10);
        a->men=0; a->wounds=0; a->escaped=0; a->follow=0;
    } else a->names[a->length++]=L'、';
    for (int i=0;i<length;i++) a->names[a->length++]=name[i];
    if (r->prison) a->escaped=1;
    if (r->follow) {
        volatile Word *out=a->names;
        out[a->length++]=L'（'; out[a->length++]=L'同'; out[a->length++]=L'行'; out[a->length++]=L'）';
        a->follow=1;
    }
    a->count++; a->men+=r->actualMen; a->wounds+=r->actualWounds;
}
