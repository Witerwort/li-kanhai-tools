// 仅在新模板中编译。游戏线程持有槽位，工具只读诊断环。两个区域互不复用。
#include "AllianceWire.h"
#ifdef ALLIANCE_DISPERSAL
#define FALL_SLOTS 6
#define QUEUE_RVA 0x21C0000
#elif defined(ALLIANCE_CONVOY)
#define FALL_SLOTS 7
#define QUEUE_RVA 0x21BF000
#else
#define FALL_SLOTS 8
#define QUEUE_RVA 0x21BE000
#endif
typedef struct { Uint next, depth, epoch, settling; Fall slots[FALL_SLOTS]; } Queue;
_Static_assert(sizeof(Trace)==128 && sizeof(Journal)==0x10000 && sizeof(Queue)<=0xD000,"Alliance layout");
#define JOURNAL ((volatile Journal*)(IMAGE+0x21CB000+ALLIANCE_SHIFT))
#define EVENTS ((Queue*)(IMAGE+QUEUE_RVA+ALLIANCE_SHIFT))

#ifdef ALLIANCE_CONVOY
_Static_assert(sizeof(Queue)+sizeof(TravelQueue)<=0x21C8000-QUEUE_RVA,"Travel storage");
#define TRAVEL ((TravelQueue*)(EVENTS+1))
#endif

#ifdef ALLIANCE_HOME
// 成功入仕专用队列，独立于诊断日志。换局时只进位代次和重置游标。
#define RETURNS ((volatile History*)(IMAGE+0x21C8000+ALLIANCE_SHIFT))
_Static_assert(sizeof(Queue)<=0xA000 && sizeof(Outcome)==20 && sizeof(History)==10272,"Homecoming layout");
static void remember(Fall *f,Obj p,int host) {
#ifdef ALLIANCE_COMPANIONS
    Obj root=f->root;
#endif
    volatile History *h=RETURNS;
    Uint serial=h->latest+1u;
    if (!serial) return;
    volatile Outcome *r=h->rows+((serial-1)&511);
    r->seq=0; r->event=f->event; r->person=W(p,0x10); r->ruler=(Word)f->king;
    r->commander=(Word)f->commander; r->host=(Byte)host; r->winner=(Byte)f->winner;
    r->date=I(f->calendar,0x34);
#ifdef ALLIANCE_COMPANIONS
    // 保持每条 20 字节。第 4 版事件字含两座城的编号和本局事件号。
    // 独立的收留君主旁表 512 × 2 字节，和原行共享提交序号。总长 11296，不触及诊断区。
    h->pad[0]=4;
    ((volatile Word*)(h+1))[(serial-1)&511]=W(FORCE(host),0x10);
    r->event=((Uint)f->city<<26)|((Uint)W(p,0x11A)<<20)|(f->event&0xFFFFF);
#endif
#ifdef ALLIANCE_FRONTIER
    Uint transfer=(serial-1)&127;
    ((volatile Wide*)(TRANSFER_TICKETS+transfer))[0]=(Word)f->king;
    (TRANSFER_TICKETS+transfer)->task=0;
#endif
    r->seq=serial; h->epoch=f->epoch; h->magic=0x334D4348u; h->latest=serial;
}
static int attacker(Obj root,Obj unit,int winner) {
    Obj base=P(root,0x7DF60);
    Wide offset=(Wide)unit-(Wide)base;
    if (!base || !offset || (offset&511) || offset>500*512 || P(root,0x7DF60+offset/64)!=unit ||
        P(unit,0)!=IMAGE+0x123E288 || !unit[0x10]) return 0;
    int id=W(unit,0x12);
    if (!id || id>5200) return 0;
    Obj p=P(root,0x148+8*id);
    return p && mapped(root,p) && W(p,0x10)==id && SERVING(p) && !SPECIAL(p) &&
        forceOf(root,p[0x118])==winner ? id:0;
}
#endif

static void trace(Fall *f,int kind,Obj p,int host,int town,int count,int extra) {
    volatile Journal *j=JOURNAL;
    Uint seq=j->latest+1u;
    if (!seq) return;
#ifdef ALLIANCE_HOME
    j->magic=0x32414C44u; j->version=3;
#else
    j->magic=0x32414C44u; j->version=2;
#endif
    volatile Trace *r=&j->rows[(seq-1)%511];
    r->serial=0; r->event=f->event; r->kind=kind; r->day=f->date; r->attempt=f->attempt;
    r->source=f->source; r->city=f->city; r->loser=f->loser; r->winner=f->winner;
    r->n=f->n; r->q=f->q; r->held=f->held; r->limit=f->limit;
    r->person=p?W(p,0x10):0; r->status=p?STATUS(p):0; r->corps=p?p[0x118]:0;
    r->flags=p?W(p,0x196):0; r->home=p?W(p,0x11A):0; r->location=p?W(p,0x11C):0;
    r->value=p?score(p):0; r->host=host; r->town=town; r->count=count; r->extra=extra;
    int n=0;
    if (p) for (int part=0x12;part<=0x24;part+=0x12) {
        for (int i=0;i<8;i++) {
            Word ch=W(p,part+i*2);
            if (!ch || ch<32 || (ch>=0xd800 && ch<=0xdfff)) break;
            r->name[n++]=ch;
        }
    }
    while(n<16) r->name[n++]=0;
    r->serial=seq; j->latest=seq;
}

static void note(Fall *f,int kind) { trace(f,kind,0,0,0,0,0); }
static int sameWorld(Obj root,Fall *f) {
    if (!root || f->root!=root || P(IMAGE,0x1FC91C0)!=root || P(root,0x148)!=f->persons ||
        P(root,0x85130)!=f->calendar || EVENTS->epoch!=f->epoch) return 0;
    Uint age=(Uint)I(f->calendar,0x450)-(Uint)f->day;
    Uint turns=(Uint)I(f->calendar,0x454)-(Uint)f->turn;
    int now=I(f->calendar,0x34);
    if (!age) return !f->elapsed && !turns && now==f->date;
    if (!f->carry || age<f->elapsed || age>10 || turns>1) return 0;
    int firstMonth=(f->date>>16)&255, firstDay=(f->date>>24)&255;
    int month=(now>>16)&255, day=(now>>24)&255;
    int change=((now&65535)-(f->date&65535))*360+(month-firstMonth)*30+day-firstDay;
    if (month<1 || month>12 || firstMonth<1 || firstMonth>12 || day<1 || day>30 ||
        firstDay<1 || firstDay>30 || (Uint)change!=age || (firstDay-1+age)/10-(firstDay-1)/10!=turns) return 0;
    f->elapsed=age;
    return 1;
}
static void finish(Fall *f,int kind) {
    if (f->pending) { note(f,kind); f->pending=0; }
}
// 占用中的日期核对通过后，还必须确认活动任务与部队均已解除。
typedef Obj (*ActiveTask)(Obj);
FRONTIER_LINK int notAssigned(Obj root,Obj p,int strict) {
    Obj task=P(root,0x85128);
    if (!task) return 0;
    Obj key=P(task,0x18),list=P(IMAGE,0x201C350);
    if (key && (!list || !P(IMAGE,0x201C348) || (Uint)I(key,0)>=(Uint)I(IMAGE,0x201C380) ||
        (P(list,(Wide)(Uint)I(key,0)*8) && (!P(IMAGE,0x19E0C10) || !I(IMAGE,0x19E0C40))))) return 0;
    if (((ActiveTask)(IMAGE+0x208A30))(p)) return 0;
    int place=W(p,0x11A);
    if (strict && (place<1 || place>46 || W(p,0x11C)!=place || !actualTown(root,place))) return 0;
    Obj units=P(root,0x7DF60);
#ifdef ALLIANCE_HOME
    if (!units) return 0;
#else
    if (!units) return !strict;
#endif
    for (int i=1;i<=500;i++) {
        Obj unit=P(root,0x7DF60+i*8);
        if (unit!=units+i*0x200 || (unit[0x10] && W(unit,0x12)==W(p,0x10))) return 0;
    }
    return 1;
}
#ifdef ALLIANCE_NEWS
// 单生产方先写行，最后发布序号。游戏线程独占 consumed，不重置生产方游标。
typedef struct {
    Uint seq,epoch;
    Word person;
    Byte force,identity;
    Uint actual,name,batch;
#ifdef ALLIANCE_STORY
    Word brief[55],text[85],points[55];
    Byte part,pad;
    Word partner,reserved;
    Uint other,check,padding[13];
#endif
} Award;
#ifdef ALLIANCE_STORY
typedef struct { Uint published,consumed,pad[6]; Award rows[2]; } Mailbox;
_Static_assert(sizeof(Award)==480 && sizeof(Mailbox)==992 && sizeof(History)+1024+sizeof(Mailbox)==0x3000,"Story layout");
#else
typedef struct { Uint published,consumed,pad[6]; Award rows[40]; } Mailbox;
_Static_assert(sizeof(Award)==24 && sizeof(Mailbox)==992 && sizeof(History)+1024+sizeof(Mailbox)==0x3000,"Award layout");
#endif
#define NEWS ((volatile Mailbox*)(IMAGE+0x21CB020))
static void deliverNews(Obj root);
#endif
static void clearEvents(void) {
#ifdef ALLIANCE_NEWS
    NEWS->consumed=NEWS->published;
#endif
    Queue *q=EVENTS;
    q->epoch++;
#ifdef ALLIANCE_CONVOY
    TRAVEL->root=0;
    for (int k=0;k<TRAVEL_GROUPS;k++) TRAVEL->groups[k].count=0;
#endif
#ifdef ALLIANCE_HOME
    RETURNS->magic=0; RETURNS->latest=0; RETURNS->epoch=q->epoch; RETURNS->magic=0x334D4348u;
#endif
    for (int k=0;k<FALL_SLOTS;k++) finish(q->slots+k,24);
}
// 每次实际观察都锁定失格，早于旧君主、城主、重复阶段及跨日等待。
// old 保留原人号供胜方所得统计。seen 为零后不能在同一场重新取得资格。
static int observe(Obj root,Fall *f,int first) {
    for (int i=1;i<=1650;i++) if (f->old[i]) {
        Obj p=PERSON(i);
        if (!mapped(root,p) || W(p,0x10)!=(f->old[i]&0x1fff)) { finish(f,20); return 0; }
        int state=STATUS(p), previous=first?state:f->seen[i];
        if (first) trace(f,4,p,0,0,0,0);
        else if (!previous) continue;
        int prior=previous&0x3f;
        int employer=forceOf(root,p[0x118]);
        if (SPECIAL(p) || !state || state>6 || (prior>=5 && state!=prior) ||
            (state!=6 && employer && employer!=f->loser)) {
            f->seen[i]=0;
            trace(f,27,p,0,0,prior,0);
        } else {
            f->seen[i]=(Byte)(state==prior?previous:state);
        }
    }
    return 1;
}
static void checkpoint(int source) {
    Queue *q=EVENTS;
    if (q->depth || q->settling) return;
    q->settling=1;
    Obj root=P(IMAGE,0x1FC91C0);
#ifdef ALLIANCE_CONVOY
    arrivals(root);
#endif
    for (int k=0;k<FALL_SLOTS;k++) {
        Fall *f=q->slots+k;
        if (f->pending!=2) continue;
        f->source=source;
        Uint previousDays=f->elapsed;
        if (!sameWorld(root,f)) { finish(f,23); continue; }
        if (f->elapsed && (f->elapsed!=previousDays || source==4))
            trace(f,36,0,0,0,(int)f->elapsed,I(f->calendar,0x34));
        if (!observe(root,f,0)) continue;
        // 队尾、命令和部队阶段可能同帧执行；同一阶段不连续消耗重试机会。
        if (f->carry && (f->elapsed || f->attempt>=3) && source!=4) {
            // 已确认的忙碌者只等本次原生清理，期间仅观察身份，不重抽、不反复写日志。
            if (f->pending && (FORCE(f->loser)!=f->fallen || FORCE(f->winner)!=f->victor ||
                W(f->fallen,0x10) || W(f->victor,0x10)!=f->king || CITY(f->city)!=f->town ||
                !actualTown(root,f->city) || forceOf(root,f->town[0x30])!=f->winner)) finish(f,23);
            continue;
        }
        int bit=1<<source;
        if (f->visited&bit) {
            if (source!=1 && source!=4) {
                if (++f->cycles>=8) finish(f,22);
                continue;
            }
            if (++f->cycles>3) { finish(f,22); continue; }
        } else f->visited|=bit;
        f->attempt++;
        f->reason=0;
        resolve(root,f);
        if (f->pending && (f->attempt>=4 || source==4)) finish(f,22);
    }
#ifdef ALLIANCE_NEWS
    if (root) deliverNews(root);
#endif
    q->settling=0;
}

typedef Wide (*OneArg)(Obj);
typedef Wide (*NoArgs)(void);
typedef Wide (*LoadArgs)(Obj,Obj);
Wide QueueEnd(Obj root) {
    Wide value=((OneArg)(IMAGE+0x2EADC0))(root);
    checkpoint(1);
    return value;
}
Wide PostOrders(void) {
    Wide value=((NoArgs)(IMAGE+0x2CACE0))();
    checkpoint(2);
    return value;
}
Wide PostUnits(void) {
    Wide value=((NoArgs)(IMAGE+0x265A70))();
    checkpoint(3);
    return value;
}
Wide BusyEnd(void) {
    Wide value=((NoArgs)(IMAGE+0x2C6200))();
    checkpoint(4);
    return value;
}
Wide LoadWorld(Obj a,Obj b) {
    clearEvents();
    return ((LoadArgs)(IMAGE+0x2E7360))(a,b);
}
Wide NewWorld(Obj a) {
    clearEvents();
    return ((OneArg)(IMAGE+0x2EADF0))(a);
}

static Fall *startEvent(Obj root,Obj town,Obj district,int source) {
    Queue *q=EVENTS;
    Obj calendar=P(root,0x85130);
    if (!calendar || q->settling) return 0;
    Fall *f=0;
    int id=W(town,0x4E);
    for (int k=0;k<FALL_SLOTS;k++) {
        Fall *old=q->slots+k;
        if (old->pending && !sameWorld(root,old)) finish(old,23);
        if (!old->pending) { if (!f) f=old; continue; }
        if (old->town==town && old->city==id) { note(old,25); return 0; }
    }
    if (!f) { trace(q->slots,26,0,0,id,0,0); return 0; }
    f->root=root; f->calendar=calendar; f->date=I(calendar,0x34); f->day=I(calendar,0x450);
    f->elapsed=f->carry=0; f->turn=I(calendar,0x454);
    f->event=++q->next; f->epoch=q->epoch; f->source=source;
    f->held=f->limit=f->attempt=f->visited=f->cycles=f->n=f->q=0;
    f->reason=0; f->city=id; f->loser=0; f->winner=district[0x10];
    int eligible=prepare(root,town,district,f);
#ifdef ALLIANCE_HOME
    if (f->n) {
        trace(f,35,0,PARAM(0,80),PARAM(1,3),PARAM(2,60),0);
        trace(f,37,0,0,0,PARAM(3,500),PARAM(4,1000));
    }
#else
    if (f->n) trace(f,35,0,PARAM(0,85),PARAM(3,5),PARAM(1,12),PARAM(2,4));
#endif
    if (!eligible) {
#ifdef ALLIANCE_RECOGNIZED
        note(f,f->reason);
#else
        note(f,f->n?3:2);
#endif
        return 0;
    }
    f->pending=1;
    note(f,1);
    return f;
}

static void afterEvent(Obj root,Fall *f) {
    if (!f || !f->pending) return;
    if (!sameWorld(root,f)) { finish(f,23); return; }
    if (!observe(root,f,1)) return;
    f->pending=2;
    note(f,5);
}

