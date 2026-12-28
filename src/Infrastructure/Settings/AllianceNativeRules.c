// 败者联盟 · 曲海简中 2.7 / 2.8。仅限已核对的两处攻城结算。
// 由本目录 BuildAlliance.py 在开发期生成 AllianceNativeCode.cs。两阶段版使用进程内临时队列和诊断环。
typedef unsigned char Byte;
typedef unsigned short Word;
typedef unsigned int Uint;
typedef unsigned __int64 Wide;
typedef Byte *Obj;
typedef Wide (*Conquer)(Obj,Obj,Obj,Uint);
typedef int (*Check)(Obj);
typedef int (*Join)(Obj,Obj,Obj,int,int,int,int);
extern Byte __ImageBase;
// 旧版本精确重建仅用于识别与撤销。新布局为曲海成长计算让出原入口附近的空间。
#ifdef ALLIANCE_RELOCATED
#define ALLIANCE_SHIFT 0x400
#else
#define ALLIANCE_SHIFT 0
#endif
#define IMAGE (&__ImageBase - (0x21BA000 + ALLIANCE_SHIFT - 0x1000))
#define W(p,k) (*(Word*)((p)+(k)))
#define I(p,k) (*(int*)((p)+(k)))
#define P(p,k) (*(Obj*)((p)+(k)))
#define CITY(i) P(root,0xDAA8+8*(i))
#define FORCE(i) P(root,0xDCA0+8*(i))
#define CORPS(i) P(root,0xDE40+8*(i))
#define PERSON(i) (P(root,0x148)+0x200*(i))
#define VALID(p) (((Check)(IMAGE+0x2F21F0))(p))
#define NORMAL(i) ((Uint)((i)-1)<45)
// 旧版参数仍按原常量编译。自定义表只读，位于原预留区域末端，参数顺序与 AllianceOptions 对齐。
#ifdef ALLIANCE_SETTLEMENT
#ifdef ALLIANCE_HOME
#ifdef ALLIANCE_FRONTIER
#define HOME_PARAMS 0x21DEFB0
#else
#define HOME_PARAMS (0x21BDF80+ALLIANCE_SHIFT)
#endif
#define PARAM(i,def) ((i)==7?95:(i)==9 || (i)==11?1:I(IMAGE,HOME_PARAMS+4*(i)))
#else
#define PARAM(i,def) I(IMAGE,0x21BDF80+4*(i))
#endif
#elif defined(ALLIANCE_ADVANCED)
#define PARAM(i,def) I(IMAGE,0x21BBF80+4*(i))
#else
#define PARAM(i,def) (def)
#endif
#ifdef ALLIANCE_FRONTIER
// 旧五项继续使用 32 位字段。额外的整数参数均可用单字节。
#define TUNING(i) (IMAGE[HOME_PARAMS+20+(i)])
#endif
#define FRONTIER_LINK static
#define STATUS(o) ((o)[0x11E])
#define SERVING(o) ((Uint)(STATUS(o)-1)<4)
#define SPECIAL(o) (W(o,0x196)&0x2000)
#define MIN(x,y) ((x)<(y)?(x):(y))
#define MAX(x,y) ((x)>(y)?(x):(y))
typedef struct { int cities, soldiers, staff, stars, town, ruler, reserved; Wide weight; } House;
#ifdef ALLIANCE_BREAKOUT
typedef struct { int slot, host, men, lead, prison;
#ifdef ALLIANCE_COMPANIONS
    int wounds,actualMen,actualWounds,follow;
#endif
} Route;
#else
typedef struct { int slot, host, men, lead; } Route;
#endif
typedef struct { Word old[1651]; int n,q,ruler,loser,winner,city,king; Uint random; Obj persons,fallen,victor,town;
#ifdef ALLIANCE_SETTLEMENT
    Obj root,calendar;
    Uint epoch,event,elapsed,carry;
    int turn;
    int source,pending,date,day,held,limit,attempt,visited,cycles,reason;
#ifdef ALLIANCE_HOME
    int commander;
#endif
    Byte seen[1651];
#ifdef ALLIANCE_DISPERSAL
    Byte oldAffinity;
#endif
#endif
} Fall;
#ifdef ALLIANCE_CONVOY
#define STAR 0x2000
#define PERSON_ID(w) ((w)&0x1fff)
#ifdef ALLIANCE_PARTY_SIZE
#define PARTY_SIZE 16
#else
#define PARTY_SIZE 6
#endif
#define TRAVEL_GROUPS 8
#ifdef ALLIANCE_DISPERSAL
typedef struct {
    Uint due;
    Word slot,person;
    Uint place:6, town:6, host:6, ruler:13;
} Traveler;
_Static_assert(sizeof(Traveler)==12,"Dispersal traveler layout");
typedef struct {
    Uint event;
    Word king,commander;
    Byte origin,winner,count;
    Traveler members[PARTY_SIZE];
} Journey;
#else
typedef struct { Word slot,person,place; } Traveler;
typedef struct {
    Uint due,event;
    Word king,commander,ruler;
    Byte origin,winner,host,town,count;
    Traveler members[PARTY_SIZE];
} Journey;
#endif
typedef struct {
    Obj root,persons,calendar;
    Uint day,date,turn;
    Journey groups[TRAVEL_GROUPS];
} TravelQueue;
static void arrivals(Obj);
static void convoyRoute(Obj,Route*,int,int,int,int);
#ifdef ALLIANCE_DISPERSAL
static int inclination(Obj,int);
static int affinityGap(int,int,int);
#endif
#else
#define PERSON_ID(w) (w)
#endif
static int prepare(Obj,Obj,Obj,Fall*);
static void resolve(Obj,Fall*);

#ifdef ALLIANCE_SETTLEMENT
static int score(Obj);
FRONTIER_LINK int mapped(Obj,Obj);
FRONTIER_LINK int actualTown(Obj,int);
FRONTIER_LINK int forceOf(Obj,int);
void *_ReturnAddress(void);
#pragma intrinsic(_ReturnAddress)
#pragma code_seg(".text$b")
#include "AllianceSettlement.h"
#endif

// Win64 双入口同一原型。原函数在每条路径上恰调用一次，保留其返回值。
#pragma code_seg(push, ".text$a")
Wide AllianceConquest(Obj town, Obj district, Obj unit, Uint option) {
#ifdef ALLIANCE_SETTLEMENT
    Obj root=P(IMAGE,0x1FC91C0);
    int source=((Obj)_ReturnAddress()==IMAGE+0x271C4E)?5:6;
    Fall *battle=root && town && district && unit ? startEvent(root,town,district,source) : 0;
#ifdef ALLIANCE_HOME
    if (battle) battle->commander=attacker(root,unit,battle->winner);
#endif
    EVENTS->depth++;
    Wide result=((Conquer)(IMAGE+0x25CBA0))(town,district,unit,option);
    EVENTS->depth--;
    afterEvent(root,battle);
#else
    Fall battle;
    Obj root=P(IMAGE,0x1FC91C0);
    int ready=root && town && district && unit && prepare(root,town,district,&battle);
    Wide result=((Conquer)(IMAGE+0x25CBA0))(town,district,unit,option);
    if (ready && root==P(IMAGE,0x1FC91C0)) resolve(root,&battle);
#endif
    return result;
}
#pragma code_seg(pop)
#pragma code_seg(".text$b")

FRONTIER_LINK int forceOf(Obj root, int district) {
    if (district<1 || district>51) return 0;
    Obj d=CORPS(district);
    return d && P(d,0)==IMAGE+0x129FEC8 && d[0x11] ? d[0x10] : 0;
}
#ifdef ALLIANCE_HOME
// 寻路与接收再调用原生节点检查。6D808 指向 CObjectData，不能当作 6C860 的 CAreaData。
static int activeNode(Obj root, Obj node, int id) {
    Obj area=P(root,0x6D808+id*8);
#ifdef ALLIANCE_RECOGNIZED
    return area && P(area,0)==IMAGE+0x129FDF0 && VALID(node);
#else
    return area && P(area,0)==IMAGE+0x129FF98 && VALID(node);
#endif
}
#endif
FRONTIER_LINK int actualTown(Obj root, int id) {
    Obj city=CITY(id);
#if defined(ALLIANCE_HOME) && !defined(ALLIANCE_RECOGNIZED)
    return city && P(city,0)==IMAGE+0x129FD10 && W(city,0x4E)==id && !city[0x69] && activeNode(root,city,id);
#else
    return city && P(city,0)==IMAGE+0x129FD10 && W(city,0x4E)==id && !city[0x69];
#endif
}
FRONTIER_LINK int mapped(Obj root, Obj officer) {
    int id=W(officer,0x10);
    return id>0 && id<=5200 && P(officer,0)==IMAGE+0x12A00D0 && P(root,0x148+8*id)==officer;
}
FRONTIER_LINK int reigning(Obj root,int host,int id) {
    if (id<=0 || id>5200 || !FORCE(host) || P(FORCE(host),0)!=IMAGE+0x129FE58 ||
        W(FORCE(host),0x10)!=id) return 0;
    Obj p=P(root,0x148+8*id);
    return p && mapped(root,p) && W(p,0x10)==id && STATUS(p)==1 && forceOf(root,p[0x118])==host;
}
static int score(Obj p) {
    int first=0, second=0, sum=0;
    for (int k=0;k<5;k++) {
        int v=p[0x124+k];
        sum+=v;
        if (v>first) { second=first; first=v; }
        else if (v>second) second=v;
    }
    return 50*first+30*second+4*sum;
}
static Uint draw(Fall *f, Uint max) {
    Uint x=f->random;
    x^=x<<13; x^=x>>17; x^=x<<5;
    f->random=x;
    return (Uint)(((Wide)x*max)>>32);
}
static int prepare(Obj root, Obj town, Obj district, Fall *f) {
    int id=W(town,0x4E);
#ifdef ALLIANCE_RECOGNIZED
    // 攻城识别沿用城自身和原军团关系。地物只用于判定可通行和可接收的节点。
    f->reason=41;
    if (id<1 || id>46 || CITY(id)!=town || P(town,0)!=IMAGE+0x129FD10) return 0;
    int lost=forceOf(root,town[0x30]), win=district[0x10];
    if (NORMAL(lost)) f->loser=lost;
    if (!actualTown(root,id)) return 0;
    f->reason=42;
    if (!NORMAL(lost) || !FORCE(lost) || P(FORCE(lost),0)!=IMAGE+0x129FE58) return 0;
    f->reason=44;
    if (!NORMAL(win) || lost==win || !FORCE(win) || P(FORCE(win),0)!=IMAGE+0x129FE58 ||
        P(district,0)!=IMAGE+0x129FEC8 || !VALID(district)) return 0;
    f->reason=43;
    for (int i=1;i<=46;i++)
        if (i!=id && actualTown(root,i) && forceOf(root,CITY(i)[0x30])==lost) return 0;
    f->reason=45;
    if (!P(root,0x148)) return 0;
#else
    if (id<1 || id>46 || CITY(id)!=town || !actualTown(root,id) || !P(root,0x148)) return 0;
    int lost=forceOf(root,town[0x30]), win=district[0x10];
#ifdef ALLIANCE_SETTLEMENT
    f->loser=lost;
#endif
    if (!NORMAL(lost) || !NORMAL(win) || lost==win || !FORCE(lost) || !FORCE(win) ||
        P(FORCE(win),0)!=IMAGE+0x129FE58 || P(FORCE(lost),0)!=IMAGE+0x129FE58 ||
        !W(FORCE(win),0x10) || !W(FORCE(lost),0x10) ||
        P(district,0)!=IMAGE+0x129FEC8 || !VALID(district)) return 0;
    for (int i=1;i<=46;i++)
        if (i!=id && actualTown(root,i) && forceOf(root,CITY(i)[0x30])==lost) return 0;
#endif
    f->n=f->q=0; f->loser=lost; f->winner=win; f->city=id;
    f->ruler=W(FORCE(lost),0x10); f->king=W(FORCE(win),0x10);
    if (!reigning(root,lost,f->ruler) || !reigning(root,win,f->king)) return 0;
#ifdef ALLIANCE_DISPERSAL
    f->oldAffinity=P(root,0x148+8*f->ruler)[0xF6];
#endif
    f->persons=P(root,0x148); f->fallen=FORCE(lost); f->victor=FORCE(win); f->town=town;
    f->random=0x9e3779b9u ^ (id<<16) ^ (win<<8) ^ lost;
    int hasRuler=0;
    for (int i=1;i<=1650;i++) {
        Obj p=PERSON(i);
        f->old[i]=0;
#ifdef ALLIANCE_HOME
        if (!SERVING(p) || forceOf(root,p[0x118])!=lost || !mapped(root,p)) continue;
        f->n++;
        if (SPECIAL(p) && W(p,0x10)!=f->ruler) continue;
#else
        if (!SERVING(p) || SPECIAL(p) || forceOf(root,p[0x118])!=lost || !mapped(root,p)) continue;
        f->n++;
#endif
        int person=W(p,0x10);
        f->random=f->random*16777619u ^ person;
        if (person==f->ruler) { hasRuler=1; continue; }
#ifdef ALLIANCE_BREAKOUT
        int value=score(p);
        #ifdef ALLIANCE_CONVOY
        if (STATUS(p)!=1) {
            int notable=value>=100*PARAM(0,85);
            f->old[i]=(Word)(person | (notable?STAR:0));
            f->q+=notable;
        }
#else
        if (STATUS(p)!=1 && value>=100*PARAM(0,85)) {
#ifdef ALLIANCE_HOME
            f->old[i]=(Word)person;
#else
            // 低于 80 仍可按自定义门槛参与在野分配，不能在攻城后补入突围名单。
            f->old[i]=(Word)(person | (value<8000?0x2000:0));
#endif
            f->q++;
        }
#endif
#else
        if (STATUS(p)!=1 && score(p)>=100*PARAM(0,85)) { f->old[i]=(Word)person; f->q++; }
#endif
    }
    if (!f->random) f->random=1;
#ifdef ALLIANCE_HOME
#ifdef ALLIANCE_RECOGNIZED
    if (hasRuler) f->reason=f->q?0:3;
#endif
    return hasRuler && f->q>0;
#else
    return hasRuler && f->n>=PARAM(1,12) && f->q>=PARAM(2,4);
#endif
}
#ifndef ALLIANCE_HOME
static int quota(Fall *f,int held,int count,int owned,int total) {
#ifdef ALLIANCE_CHRONICLE
    if (PARAM(10,0)) {
        if (count<5 || total<1 || owned*5>=total*3) return 0;
        int cap=count>=20?5:count>=15?4:count>=10?3:count>=7?2:1;
        return held ? MIN(MIN((f->n+9)/10,(f->q+2)/3),cap) : 1;
    }
#endif
    if (count<5 || held*5<f->q || total<1 || owned*5>=total*3) return 0;
    int base=MAX(1,MIN(f->n*8/100,f->q/5));
    int win=held*5<f->q*2?1:held*5<f->q*3?2:5;
    int cap=count>=20?5:count>=15?4:count>=10?3:count>=7?2:1;
    int ratio=10*owned/total;
    int percent=ratio<3?100:ratio==3?80:ratio==4?60:30;
    int amount=MIN(MIN(base,win),cap)*MIN(cap*20,percent);
    return amount/100+(draw(f,100)<(Uint)(amount%100));
}
static int weaker(House *a, House *b) {
    if (a->weight!=b->weight) return a->weight<b->weight;
    if (a->cities!=b->cities) return a->cities<b->cities;
    if (a->soldiers!=b->soldiers) return a->soldiers<b->soldiers;
    return a->staff<b->staff;
}
#endif
static int dislikes(Obj p,int ruler) {
    for (int i=0;i<8;i++) if (W(p,0x108+i*2)==ruler) return 1;
    return 0;
}
static int freeOfficer(Obj root, Obj p) {
    return mapped(root,p) && STATUS(p)==5 && !p[0x118] && !(W(p,0x196)&0x2001);
}
static Obj districtAt(Obj root, int town, int host) {
    if (!town || !actualTown(root,town)) return 0;
#ifdef ALLIANCE_RECOGNIZED
    if (!activeNode(root,CITY(town),town)) return 0;
#endif
    int id=CITY(town)[0x30];
    if (forceOf(root,id)!=host) return 0;
    Obj d=CORPS(id);
    return W(d,0x12) && VALID(d) ? d : 0;
}
#ifdef ALLIANCE_BREAKOUT
typedef Obj (*TaskOf)(Obj);
typedef Obj (*TownOf)(Obj,int);
// 267CE1 亡国清算清军团和旧势力。21D810 将城、关、部队编码到不同区间。
// 24A300 先按非零所属城查询原生表，进入前先排除空表和活动任务。
static int captive(Obj root, Obj p, int place, int winner) {
    // 2C5010 的玩家俘虏可能仍在人工处置队列。2F1820 从日历 +3A 选玩家势力。
    Obj calendar=P(root,0x85130);
    if (!calendar || calendar[0x3A]==winner || STATUS(p)!=6 || p[0x118] || p[0x19D] ||
        (W(p,0x196)&0x2011) ||
        place<1 || place>46 || W(p,0x11A)!=place || W(p,0x11C)!=place ||
        !districtAt(root,place,winner) || !P(root,0x85128)) return 0;
    Obj key=P(root,0x80), list=P(IMAGE,0x201C350);
    Uint size=I(IMAGE,0x201C380);
    if (!key || !P(IMAGE,0x201C348) || !list || (Uint)I(key,0)>=size) return 0;
    Obj node=P(list,(Wide)(Uint)I(key,0)*8);
    int left=62;
    while (node && P(node,0)!=CITY(place)) {
        if (!P(node,0) || --left==0) return 0;
        node=P(node,8);
    }
    if (!node) return 0;
    key=P(P(root,0x85128),0x18);
    if (key && ((Uint)I(key,0)>=size || (P(list,(Wide)(Uint)I(key,0)*8) &&
        (!P(IMAGE,0x19E0C10) || !I(IMAGE,0x19E0C40))))) return 0;
#ifdef ALLIANCE_HOME
    // 被俘时所在地已可改为城址，仍需确认部队表没有占用这个人号。
    return ((TownOf)(IMAGE+0x2EFDC0))(root,place)==CITY(place) && notAssigned(root,p,0);
#else
    return ((TownOf)(IMAGE+0x2EFDC0))(root,place)==CITY(place) && !((TaskOf)(IMAGE+0x208A30))(p);
#endif
}
// 仅判定一次，独立于原有名额和路由随机序列。0x4000 标记获选资格，人物号不超过 5200。
static int escape(Obj root, Fall *f, Obj p, int place) {
    int value=score(p);
    Obj calendar=P(root,0x85130);
#ifdef ALLIANCE_DISPERSAL
    if (!calendar || !captive(root,p,place,f->winner)) return 0;
#elif defined(ALLIANCE_HOME)
    if (!calendar || value<100*PARAM(0,85) || !captive(root,p,place,f->winner)) return 0;
#else
    if (!calendar || value<8000 || value<100*PARAM(0,85) || !captive(root,p,place,f->winner)) return 0;
#endif
#ifdef ALLIANCE_FRONTIER
    Uint chance=TUNING(2+(value>=8500)+(value>=9000)+(value>=9500)+(value>=10000));
#else
    Uint chance=value<8500?40:value<9000?55:value<9500?70:value<10000?85:90;
#endif
    Uint x=f->random ^ (W(p,0x10)*0x9e3779b9u) ^ I(calendar,0x450);
    x^=x<<13; x^=x>>17; x^=x<<5;
#ifdef ALLIANCE_DISPERSAL
    if (value<100*PARAM(0,85)) chance=IMAGE[0x21C03F6];
    if (chance>0 && chance<100) {
        int affinity=(37-affinityGap(p[0xF6],f->oldAffinity,37))/4;
        int adjustment=inclination(p,0x1A4)/2+inclination(p,0x1B4)/2+affinity;
        int result=(int)chance+adjustment*IMAGE[0x21C03F7]/100;
        chance=(Uint)MAX(0,MIN(100,result));
    }
    trace(f,55,p,0,place,chance,(int)((Wide)x*100>>32));
#endif
    return ((Wide)x*100>>32)<chance;
}
#endif
#ifdef ALLIANCE_CHRONICLE
typedef Obj (*LogManager)(void);
typedef void (*Report)(Obj,int,int,int,int,int,Word*,Word*,int,int,int,int);

// 姓和名各有 9 个 UTF-16 单元（含结束符）。拒绝截断、控制码和格式转义。
static int addName(Word *text, Obj p) {
    int n=0;
    for (int part=0x12;part<=0x24;part+=0x12) {
        for (int i=0;;i++) {
            Word ch=W(p,part+2*i);
            if (!ch) break;
#ifdef ALLIANCE_STORY
            if (ch==0xfffd) return 0;
#endif
            if (i>=8 || ch<32 || ch=='^' || ch=='~' || (ch>=0xd800 && ch<=0xdfff)) return 0;
            text[n++]=ch;
        }
    }
    return n;
}

#ifdef ALLIANCE_COMPANIONS
#include "AllianceCompanions.h"
#else
// 27365A 的公共履历，短长栏同文。普通登用类型 2 会被 5D3FA0 限为玩家方。
// 类型 0、公开标志 1 保留接收军团归属，供旁观时查看，无关联地图位置。
// 复核结束后只报一次，消息资源未就绪时不回退已完成的入仕。
#ifdef ALLIANCE_BREAKOUT
__declspec(noinline) static void announce(Obj root, Obj p, int ruler, int corps, int escaped, int reinforced) {
#else
__declspec(noinline) static void announce(Obj root, Obj p, int ruler, int corps) {
#endif
    Obj calendar=P(root,0x85130);
    if (!calendar || W(calendar,0x165A)>2000) return;
    int slot=(W(calendar,0x165A)+1)%2001;
    Obj log=P(root,0x795B8+8*slot);
    if (!log || P(log,0)!=IMAGE+0x12A0AD0) return;
#ifdef ALLIANCE_BREAKOUT
    Word text[54]; // 5+16+5+4+3+16+2+1=52，短栏最多 55（含结束符）。
#else
    Word text[44];
#endif
    volatile Word *out=text;
#ifdef ALLIANCE_HOME
    out[0]=L'败'; out[1]=L'军'; out[2]=L'归'; out[3]=L'途'; out[4]=L'：';
#else
    out[0]=L'败'; out[1]=L'者'; out[2]=L'联'; out[3]=L'盟'; out[4]=L'：';
#endif
    int n=addName(text+5,p);
    if (!n) return;
    n+=5;
#ifdef ALLIANCE_BREAKOUT
    if (escaped) {
        out[n++]=L'趁'; out[n++]=L'乱'; out[n++]=L'逃'; out[n++]=L'脱'; out[n++]=L'，';
        if (reinforced) {
            out[n++]=L'率'; out[n++]=L'领'; out[n++]=L'残'; out[n++]=L'部';
        }
    }
#endif
    out[n++]=L'投'; out[n++]=L'奔'; out[n++]=L'了';
    int m=addName(text+n,P(root,0x148+8*ruler));
    if (!m) return;
    n+=m;
    out[n++]=L'军'; out[n++]=L'。'; out[n]=0;
    Obj manager=((LogManager)(IMAGE+0x160BF0))();
    if (manager!=IMAGE+0x1A37808 || P(manager,0)!=IMAGE+0x128F8D0 || P(IMAGE,0x1FC91C0)!=root) return;
    ((Report)(IMAGE+0x835140))(manager,0,corps,0,1,I(calendar,0x450),text,text,W(p,0x10),0,0,0);
}
#endif
#endif
static void send(Obj root, Fall *f, House *homes, Route *r) {
    Obj p=PERSON(r->slot);
#ifdef ALLIANCE_SETTLEMENT
    f->reason=16;
    if (!sameWorld(root,f) || (!r->prison && !notAssigned(root,p,f->elapsed!=0))) return;
#endif
#ifdef ALLIANCE_COMPANIONS
    House *h=homes;
#else
    House *h=homes+r->host;
#endif
    Obj d=districtAt(root,h->town,r->host);
#ifdef ALLIANCE_BREAKOUT
    if (!d || !mapped(root,p) || W(p,0x10)!=PERSON_ID(f->old[r->slot]) ||
        (r->prison ? !captive(root,p,r->prison,f->winner) : !freeOfficer(root,p)) ||
        !reigning(root,r->host,h->ruler) ||
#else
    if (!d || !freeOfficer(root,p) || W(p,0x10)!=PERSON_ID(f->old[r->slot]) || !reigning(root,r->host,h->ruler) ||
#endif
        dislikes(p,h->ruler) || r->host==f->winner) return;
    Obj town=CITY(h->town);
    int corps=town[0x30];
#ifdef ALLIANCE_CHRONICLE
    // 24A6D0 检查第七参数，开启履历时关闭游戏原有的条件报告，避免重复。
#ifdef ALLIANCE_SETTLEMENT
    f->reason=17;
#endif
    if (((Join)(IMAGE+0x24A300))(p,d,town,0,0,0,!PARAM(9,0))!=1) return;
#ifdef ALLIANCE_SETTLEMENT
    f->reason=18;
    if (!sameWorld(root,f)) return;
#endif
    if (root!=P(IMAGE,0x1FC91C0) || P(root,0x148)!=f->persons) return;
#ifdef ALLIANCE_BREAKOUT
    if (r->prison && (p[0x19D] || (W(p,0x196)&0x2011))) return;
#endif
#else
    if (((Join)(IMAGE+0x24A300))(p,d,town,0,0,0,1)!=1) return;
#endif
    if (root!=P(IMAGE,0x1FC91C0) || STATUS(p)!=4 || p[0x118]!=corps || W(p,0x11A)!=h->town ||
        CITY(h->town)!=town || town[0x30]!=corps || districtAt(root,h->town,r->host)!=d ||
        (p[0x196]&1) || !mapped(root,p) || W(p,0x10)!=PERSON_ID(f->old[r->slot])) return;
    W(p,0x11C)=(Word)h->town;
    p[0x120]=(Byte)PARAM(7,95);
    int cap=((Check)(IMAGE+0x20B900))(town);
#ifdef ALLIANCE_CHRONICLE
    if (root!=P(IMAGE,0x1FC91C0) || P(root,0x148)!=f->persons) return;
#endif
    if (W(p,0x11C)!=h->town || p[0x120]!=PARAM(7,95) || STATUS(p)!=4 || p[0x118]!=corps ||
        W(p,0x11A)!=h->town || (p[0x196]&1)) return;
#ifdef ALLIANCE_CHRONICLE
    if (!mapped(root,p) || W(p,0x10)!=PERSON_ID(f->old[r->slot]) || CITY(h->town)!=town || town[0x30]!=corps ||
        districtAt(root,h->town,r->host)!=d || !reigning(root,r->host,h->ruler)) return;
#endif
    int soldiers=I(town,0x3C);
    if (soldiers>=0 && soldiers<cap && cap<=300000)
        I(town,0x3C)=soldiers+MIN(r->men,cap-soldiers);
#ifdef ALLIANCE_CHRONICLE
#ifdef ALLIANCE_BREAKOUT
#ifdef ALLIANCE_SETTLEMENT
    f->reason=0;
#ifdef ALLIANCE_HOME
    int wounded=I(town,0x40);
    if (wounded>=0 && wounded<cap && cap<=300000)
#ifdef ALLIANCE_COMPANIONS
        I(town,0x40)=wounded+MIN(r->wounds,cap-wounded);
    r->actualMen=I(town,0x3C)-soldiers;
    r->actualWounds=I(town,0x40)-wounded;
#else
        I(town,0x40)=wounded+MIN(PARAM(4,1000),cap-wounded);
#endif
    remember(f,p,r->host);
    trace(f,19,p,r->host,h->town,I(town,0x3C)-soldiers,I(town,0x40)-wounded);
#else
    trace(f,19,p,r->host,h->town,I(town,0x3C)-soldiers,r->men);
#endif
#endif
#ifndef ALLIANCE_COMPANIONS
    if (PARAM(9,0)) announce(root,p,h->ruler,corps,r->prison,I(town,0x3C)>soldiers);
#endif
#else
    if (PARAM(9,0)) announce(root,p,h->ruler,corps);
#endif
#endif
}
#ifdef ALLIANCE_HOME
#include "AllianceHomecoming.h"
#else
__declspec(noinline) static void resolve(Obj root,Fall *f) {
#ifdef ALLIANCE_SETTLEMENT
    if (!sameWorld(root,f) || FORCE(f->loser)!=f->fallen || FORCE(f->winner)!=f->victor ||
        CITY(f->city)!=f->town || !reigning(root,f->winner,f->king) || !actualTown(root,f->city)) {
        finish(f,23); return;
    }
    int owner=forceOf(root,CITY(f->city)[0x30]);
    if (owner && owner!=f->loser && owner!=f->winner) { finish(f,23); return; }
    int ruler=W(FORCE(f->loser),0x10);
    if (ruler && ruler!=f->ruler) { finish(f,23); return; }
    if (ruler) { note(f,6); return; }
    if (owner!=f->winner) { note(f,7); return; }
    int waiting=0,ready=0,delayed=0;
    if (f->elapsed && (owner!=f->winner || ruler)) { finish(f,23); return; }
#else
    if (P(root,0x148)!=f->persons || FORCE(f->loser)!=f->fallen || FORCE(f->winner)!=f->victor ||
        CITY(f->city)!=f->town || !reigning(root,f->winner,f->king) || W(FORCE(f->loser),0x10) ||
        !actualTown(root,f->city) || forceOf(root,CITY(f->city)[0x30])!=f->winner) return;
#endif
    House h[46];
    int order[46], count=0,total=0;
    for (int i=1;i<=45;i++) {
        h[i].cities=h[i].stars=h[i].soldiers=h[i].staff=h[i].reserved=h[i].town=0;
        h[i].ruler=FORCE(i) && reigning(root,i,W(FORCE(i),0x10)) ? W(FORCE(i),0x10):0;
    }
    for (int i=1;i<=46;i++) {
        if (!actualTown(root,i)) continue;
        total++;
        Obj city=CITY(i);
        int id=forceOf(root,city[0x30]), army=I(city,0x3C);
#ifdef ALLIANCE_SETTLEMENT
        if (id==f->loser) { finish(f,23); return; }
#else
        if (id==f->loser) return;
#endif
        if (!NORMAL(id) || !h[id].ruler) continue;
#ifdef ALLIANCE_SETTLEMENT
        if (army<0 || army>300000) { finish(f,23); return; }
#else
        if (army<0 || army>300000) return;
#endif
        h[id].cities++;
        h[id].soldiers+=army;
        int old=h[id].town;
        if ((!old || army>I(CITY(old),0x3C)) && districtAt(root,i,id)) h[id].town=i;
    }
    int held=0;
    for (int i=1;i<=1650;i++) {
        Obj p=PERSON(i);
#ifdef ALLIANCE_SETTLEMENT
        if (f->old[i]) {
            if (!mapped(root,p) || W(p,0x10)!=(f->old[i]&0x1fff)) { finish(f,20); return; }
            int id=forceOf(root,p[0x118]),place=W(p,0x11A),state=STATUS(p);
            int wasDelayed=f->seen[i]==0x85;
            if (f->elapsed && !wasDelayed) f->seen[i]=0;
            int captured=state==6 && place>=1 && place<=46 && actualTown(root,place) &&
                forceOf(root,CITY(place)[0x30])==f->winner;
            if (captured || (SERVING(p) && id==f->winner)) held++;
            if (f->seen[i]) {
                f->seen[i]=(Byte)state;
                int reason=0;
                if (state==6) {
                    if (!PARAM(11,0) || (f->old[i]&0x2000) || f->calendar[0x3A]==f->winner)
                        { trace(f,11,p,0,0,0,0); f->seen[i]=0; }
                    else if (!captured || !captive(root,p,place,f->winner)) reason=11;
                    else ready++;
                } else if (state==5) {
                    if (p[0x118]) reason=9;
                    else if (W(p,0x196)&1) reason=8;
                    else if (!notAssigned(root,p,f->elapsed!=0)) reason=34;
                    else ready++;
                    if (reason) {
                        if (reason==8 || reason==9 || wasDelayed) { f->seen[i]=0x85; delayed++; }
                        else f->seen[i]=0x45;
                    }
                } else if (SERVING(p)) reason=10;
                if (reason) { trace(f,reason,p,0,0,0,0); waiting++; }
            }
        }
        if (!mapped(root,p) || SPECIAL(p)) continue;
        int id=forceOf(root,p[0x118]);
#else
#ifdef ALLIANCE_BREAKOUT
        int below=f->old[i]&0x2000;
        f->old[i]&=0x1fff;
#endif
        if (f->old[i] && (!mapped(root,p) || W(p,0x10)!=f->old[i])) return;
        if (!mapped(root,p) || SPECIAL(p)) { f->old[i]=0; continue; }
        int id=forceOf(root,p[0x118]);
        if (f->old[i]) {
            int place=W(p,0x11A);
            if ((STATUS(p)==6 && place>=1 && place<=46 && actualTown(root,place) &&
                forceOf(root,CITY(place)[0x30])==f->winner) || (SERVING(p) && id==f->winner)) held++;
#ifdef ALLIANCE_BREAKOUT
            if (!below && STATUS(p)==6 && escape(root,f,p,place)) f->old[i]|=0x4000;
            else
#endif
            if (!freeOfficer(root,p)) f->old[i]=0;
        }
#endif
        if (!NORMAL(id) || !SERVING(p)) continue;
        h[id].staff++;
        if (score(p)>=100*PARAM(0,85)) h[id].stars++;
        int town=W(p,0x11A);
        if (W(p,0x10)==h[id].ruler && STATUS(p)==1 && town>=1 && town<=46 && districtAt(root,town,id))
            h[id].town=town;
    }
    int mc=1,mt=1,ms=1,mq=1;
    for (int i=1;i<=45;i++) if (h[i].cities) {
        mc=MAX(mc,h[i].cities); mt=MAX(mt,h[i].soldiers);
        ms=MAX(ms,h[i].staff); mq=MAX(mq,h[i].stars);
        order[count++]=i;
    }
#ifdef ALLIANCE_SETTLEMENT
    if (f->elapsed) held=f->held;
    f->held=held;
    Uint seed=f->random;
#endif
    int limit=quota(f,held,count,mc,total);
#ifdef ALLIANCE_ADVANCED
    limit=MIN(limit,PARAM(3,5));
    int weak=MIN(count,(count*PARAM(4,30)+99)/100);
#else
#define weak ((count*3+9)/10)
#endif
#ifdef ALLIANCE_SETTLEMENT
    f->limit=limit;
    trace(f,13,0,mc,total,count,ready);
    if (waiting && f->attempt<4 && f->source!=4 && (!ready || (f->source<3 && f->attempt<3))) {
        f->carry=delayed && !ready && limit>0;
        f->random=seed; note(f,12); return;
    }
    if (waiting) note(f,22);
    if (!limit) { finish(f,held*5<f->q && !PARAM(10,0)?14:28); return; }
    if (!ready) { finish(f,29); return; }
#else
    if (!limit) return;
#endif
    for (int k=0;k<count;k++) {
        int i=order[k];
        House *a=h+i;
        a->weight=(Wide)40*a->cities*mt*ms*mq+(Wide)30*a->soldiers*mc*ms*mq+
            (Wide)15*a->staff*mc*mt*mq+(Wide)15*a->stars*mc*mt*ms;
        int j=k;
        while (j && weaker(a,h+order[j-1])) { order[j]=order[j-1]; j--; }
        order[j]=i;
    }
#ifdef ALLIANCE_SETTLEMENT
    // 只有本次提交才消耗抽签和突围判定。不得重抽或重新提交入仕。
    int hosts=0;
    for (int j=0;j<weak;j++) {
        int id=order[j];
        if (id!=f->winner && h[id].town && h[id].soldiers>=PARAM(6,5000) && h[id].cities<=PARAM(5,4)) hosts++;
        else trace(f,30,0,id,h[id].town,h[id].cities,h[id].soldiers);
    }
    if (!hosts) { finish(f,15); return; }
    for (int i=1;i<=1650;i++) if (f->old[i]) {
        Obj p=PERSON(i);
        int below=f->old[i]&0x2000;
        f->old[i]&=0x1fff;
        if (!f->seen[i] || f->seen[i]>=0x40) { f->old[i]=0; continue; }
        if (STATUS(p)==6 && !below && PARAM(11,0)) {
            if (escape(root,f,p,W(p,0x11A))) { f->old[i]|=0x4000; trace(f,32,p,0,0,0,0); }
            else { trace(f,31,p,0,0,0,0); f->old[i]=0; }
        } else if (!freeOfficer(root,p)) f->old[i]=0;
        else trace(f,33,p,0,0,0,0);
    }
#endif
    int high=0,n=0;
    Route routes[5];
    for (;n<limit;n++) {
        int selected=0,host=0,seen=0;
        for (int i=1;i<=1650;i++) if (f->old[i] && f->old[i]<0x8000) {
            Obj p=PERSON(i);
            if (high && score(p)>=9500) continue;
            for (int j=0;j<weak;j++) {
                int id=order[j];
                if (id==f->winner || !h[id].town || h[id].reserved || h[id].soldiers<PARAM(6,5000) ||
                    h[id].cities>PARAM(5,4) || dislikes(p,h[id].ruler)) continue;
                if (!draw(f,++seen)) { selected=i; host=id; }
                break;
            }
        }
        if (!selected) break;
        f->old[selected]|=0x8000; h[host].reserved=1;
        Obj p=PERSON(selected);
        if (score(p)>=9500) high=1;
        int lead=p[0x124];
#ifdef ALLIANCE_BREAKOUT
        routes[n].prison=0;
        if (f->old[selected]&0x4000) {
            routes[n].prison=W(p,0x11A);
            if (!routes[n].prison) return;
        }
        f->old[selected]&=0xbfff;
#endif
        routes[n].slot=selected; routes[n].host=host;
        routes[n].lead=lead; routes[n].men=lead>=90?900:lead>=80?700:500;
    }
    int totalMen=0;
    for (int i=0;i<n;i++) totalMen+=routes[i].men;
    if (totalMen>3000) {
        int extra=3000-500*n, byStrength[5], requested[5];
        for (int i=0;i<n;i++) {
            int rank=0;
            for (int j=0;j<n;j++)
                if (routes[j].lead>routes[i].lead || (routes[j].lead==routes[i].lead && j<i)) rank++;
            byStrength[rank]=i; requested[i]=routes[i].men; routes[i].men=500;
        }
        while (extra>0) for (int rank=0;rank<n && extra>0;rank++) {
            int i=byStrength[rank];
            if (routes[i].men<requested[i]) { routes[i].men+=100; extra-=100; }
        }
    }
    for (int i=0;i<n && root==P(IMAGE,0x1FC91C0) && f->persons==P(root,0x148);i++) {
        f->old[routes[i].slot]&=0x7fff;
        // 先按原规则分配 3000 总预算，再同步缩放每份，最后仍受实际城防容量限制。
#ifdef ALLIANCE_ADVANCED
        routes[i].men=routes[i].men*PARAM(8,100)/100;
#endif
#ifdef ALLIANCE_SETTLEMENT
        if (f->pending!=2 || !sameWorld(root,f)) break;
#endif
        send(root,f,h,routes+i);
#ifdef ALLIANCE_SETTLEMENT
        if (f->reason && sameWorld(root,f)) trace(f,f->reason,PERSON(routes[i].slot),routes[i].host,
            h[routes[i].host].town,0,routes[i].men);
#endif
    }
#ifdef ALLIANCE_SETTLEMENT
    finish(f,n?21:15);
#endif
}
#endif
