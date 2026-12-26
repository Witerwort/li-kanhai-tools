// 双版 AI 普通武将移动的候选重排。原生候选、命令、资源扣减和抵达流程仍由游戏执行。
typedef unsigned char Byte;
typedef unsigned short Word;
typedef unsigned int Uint;
typedef unsigned __int64 Wide;
typedef Byte *Obj;
extern Byte __ImageBase;
#define IMAGE (&__ImageBase - (0x21DE000-0x1000))
#define W(p,k) (*(Word*)((p)+(k)))
#define I(p,k) (*(Uint*)((p)+(k)))
#define P(p,k) (*(Obj*)((p)+(k)))
#define CITY(i) P(root,0xDAA8+8*(i))
#define FORCE(i) P(root,0xDCA0+8*(i))
#define NORMAL(i) ((Uint)((i)-1)<45)
#define TRANSFER (IMAGE[0x21DEFC5]==1)
#include "AllianceWire.h"

typedef int (*ReadAt)(Obj,int);
typedef int (*VerifyRuler)(Obj,int,int);
typedef int (*Distance)(Obj,int,Byte*);
typedef int (*Mapped)(Obj,Obj);
typedef int (*Idle)(Obj,Obj,int);
typedef void (*Command)(Obj,int);
typedef Obj (*GetTask)(Obj);
typedef int (*Hostile)(int,int);
typedef int (*Arrival)(Obj,Obj);
typedef Wide (*Stage)(void);

#define forceOf ((ReadAt)(IMAGE+MoveForceOf))
#define actualTown ((ReadAt)(IMAGE+MoveActualTown))
#define reigning ((VerifyRuler)(IMAGE+MoveReigning))
#define distanceMap ((Distance)(IMAGE+MoveDistanceMap))
#define mapped ((Mapped)(IMAGE+MoveMapped))
#define notAssigned ((Idle)(IMAGE+MoveNotAssigned))
#define RETURNS ((volatile History*)(IMAGE+0x21C8400))
#define JOURNAL ((volatile Journal*)(IMAGE+0x21CB400))

static Obj candidates(Obj list) {
    Obj key=P(list,8), rows=P(IMAGE,0x201C350);
    if (!key || !rows) return 0;
    Uint index=I(key,0);
    return index<I(IMAGE,0x201C380) ? P(rows,index*8u):0;
}

static void logTransfer(volatile Outcome *outcome, Obj p, int kind, int source, int target, int date) {
    volatile Journal *journal=JOURNAL;
    Uint seq=journal->latest+1u;
    if (!seq) return;
    volatile Trace *r=&journal->rows[(seq-1)%511];
    volatile Uint *words=(volatile Uint*)r;
    for (int i=0;i<32;i++) words[i]=0;
    r->event=outcome->event&0xFFFFF; r->kind=kind; r->day=date; r->source=7;
    r->city=outcome->event>>26; r->winner=outcome->winner;
    r->person=W(p,0x10); r->status=p[0x11E]; r->corps=p[0x118]; r->flags=W(p,0x196);
    r->home=W(p,0x11A); r->location=W(p,0x11C);
    r->host=outcome->host; r->town=target; r->extra=source;
    r->serial=seq; journal->magic=0x32414C44u; journal->version=3; journal->latest=seq;
}

static volatile Outcome *outcomeFor(int person) {
    volatile History *h=RETURNS;
    if (h->magic!=0x334D4348 || h->pad[0]!=4) return 0;
    Uint latest=h->latest, rows=latest<128?latest:128;
    for (Uint n=0;n<rows;n++) {
        Uint seq=latest-n;
        volatile Outcome *r=h->rows+((seq-1)&511);
        if (r->seq==seq && r->person==person) return r;
    }
    return 0;
}

static int staffAt(Obj root,int source,int target,int host) {
    Obj base=P(root,0x148);
    unsigned src=0,dst=0;
    for (int slot=1;slot<=1650;slot++) {
        Obj p=base+512*slot;
        int city=W(p,0x11A);
        if ((city!=source && city!=target) || W(p,0x11C)!=city ||
            (Uint)(p[0x11E]-1)>=4 || !mapped(root,p) || forceOf(root,p[0x118])!=host) continue;
        if (city==source) src++; else dst++;
    }
    return src>=3 && src>dst+2;
}

static int stillHost(Obj root,volatile Outcome *r,int host) {
    int index=(int)(r-RETURNS->rows);
    int saved=((volatile Word*)(RETURNS+1))[index];
    return r->host==host && reigning(root,host,saved);
}

static int border(Obj root, int source, int target, volatile Outcome *r, int host, int enemyKing) {
    int enemy=r->winner;
    if (!NORMAL(enemy) || host==enemy || !reigning(root,enemy,enemyKing)) return 0;
    Hostile hostile=(Hostile)(IMAGE+0x299A40);
    if (!hostile(host,enemy) || !hostile(enemy,host)) return 0;
    Byte edges[62];
    return distanceMap(root,-enemy,edges) && edges[target]==1 && edges[source]!=1;
}

static int taskTargets(Obj task,Obj town) {
    Obj key=P(task,0x38), rows=P(IMAGE,0x1FC7480), counts=P(IMAGE,0x1FC7498);
    if (!key || !rows || !counts) return 0;
    Uint index=I(key,0);
    if (index>=I(IMAGE,0x1FC74B0) || ((Wide*)counts)[index]!=1) return 0;
    Obj location=P(rows,index*8u);
    return location && I(location,8)==3 && I(location,0xC)==3 && P(location,0)==town && P(location,0x10)==town;
}

static int battlefieldDate(Obj root) {
    Obj calendar=P(root,0x85130);
    return calendar ? (int)I(calendar,0x34):0;
}

// 不能用之后单独看到的城市推定早先的调动已经完成。
static void observeTasks(Obj root,Obj completing,Obj destination) {
    if (!root || !P(root,0x148) || RETURNS->magic!=0x334D4348 || RETURNS->pad[0]!=4) return;
    Uint latest=RETURNS->latest, rows=latest<128?latest:128;
    for (Uint n=0;n<rows;n++) {
        Uint seq=latest-n,index=(seq-1)&511;
        volatile Outcome *r=RETURNS->rows+index;
        volatile TransferTicket *ticket=TRANSFER_TICKETS+(index&127);
        if (r->seq!=seq || ticket->submitted!=1 || !r->person || r->person>5200 ||
            (completing && ticket->task!=completing)) continue;
        Obj p=P(root,0x148+8*r->person);
        int target=ticket->target,host=r->host;
        if (p && mapped(root,p) && p[0x11E]==4 && forceOf(root,p[0x118])==host &&
            actualTown(root,target) && forceOf(root,CITY(target)[0x30])==host && stillHost(root,r,host)) {
            if (completing && destination==CITY(target) && W(p,0x11A)==target && W(p,0x11C)==target) {
                logTransfer(r,p,52,ticket->source,target,battlefieldDate(root));
                ticket->submitted=2;
                continue;
            }
            Obj task=((GetTask)(IMAGE+0x208A30))(p);
            if (task && task==ticket->task && I(task,0x60)==ticket->taskStart && P(task,0)==IMAGE+0x129BB48 &&
                W(task,0x2A)==ticket->source && taskTargets(task,CITY(target))) continue;
        }
        ticket->submitted=2;
    }
}

#pragma code_seg(push, ".text$a")
void FrontierSort(Obj list,int mode) {
    ((Command)(IMAGE+0x48C70))(list,mode);
    if (!TRANSFER) return;
    Obj root=P(IMAGE,0x1FC91C0),head=candidates(list),destination=P(list-32,0x18);
    if (!root || !P(root,0x148) || !destination || !head || RETURNS->magic!=0x334D4348 || RETURNS->pad[0]!=4) return;
    int date=battlefieldDate(root), month=(date&65535)*12+((date>>16)&255);
    int target=W(destination,0x4E);
    if (month<1 || month>65535 || target<1 || target>46 ||
        !actualTown(root,target) || CITY(target)!=destination) return;
    int host=forceOf(root,destination[0x30]);
    if (!NORMAL(host) || !FORCE(host) || !P(root,0x85130) || P(root,0x85130)[0x3A]==host) return;

    Obj first=P(head,0),node=head;
    if (!first || !mapped(root,first)) return;
    for (int n=0;n<1650 && node;n++,node=P(node,8)) {
        Obj p=P(node,0);
        if (!p || !mapped(root,p) || p[0x11E]!=4 || W(p,0x196)&0x2001 || forceOf(root,p[0x118])!=host) continue;
        int source=W(p,0x11A);
        if (source<1 || source>46 || source==target || W(p,0x11C)!=source || W(first,0x11A)!=source ||
            !actualTown(root,source) || forceOf(root,CITY(source)[0x30])!=host) continue;
        volatile Outcome *r=outcomeFor(W(p,0x10));
        if (!r || !stillHost(root,r,host)) continue;
        volatile TransferTicket *ticket=TRANSFER_TICKETS+((r-RETURNS->rows)&127);
        if (!ticket->enemyKing || ticket->month==month || ticket->submitted) continue;
        // 不消耗本月机会，直到原生已经提供符合敌界条件的目标。
        if (!border(root,source,target,r,host,ticket->enemyKing)) continue;
        ticket->month=(Word)month;
        ticket->target=0;
        if (!staffAt(root,source,target,host) || !notAssigned(root,p,1)) continue;
        ticket->source=(Byte)source; ticket->target=(Byte)target;
        Obj moving=P(head,0);
        for (Obj next=P(head,8);next && next!=P(node,8);next=P(next,8)) {
            Obj displaced=P(next,0);
            P(next,0)=moving;
            moving=displaced;
        }
        P(head,0)=p;
        logTransfer(r,p,50,source,target,date);
        return;
    }
}

#pragma code_seg(pop)
void FrontierSubmit(Obj command,int mode) {
    ((Command)(IMAGE+0x1D54A0))(command,mode);
    if (!TRANSFER) return;
    Obj root=P(IMAGE,0x1FC91C0),destination=P(command,0x18);
    if (!root || !destination || !P(root,0x148)) return;
    int target=W(destination,0x4E),date=battlefieldDate(root),month=(date&65535)*12+((date>>16)&255);
    if (!month || target<1 || target>46 || CITY(target)!=destination) return;
    int host=forceOf(root,destination[0x30]);
    Obj node=candidates(command);
    for (int n=0;n<1650 && node;n++,node=P(node,8)) {
        Obj p=P(node,0);
        if (!p || !mapped(root,p) || !(W(p,0x196)&1)) continue;
        volatile Outcome *r=outcomeFor(W(p,0x10));
        if (!r || !stillHost(root,r,host) || forceOf(root,p[0x118])!=host) continue;
        volatile TransferTicket *ticket=TRANSFER_TICKETS+((r-RETURNS->rows)&127);
        if (!ticket->target || target!=ticket->target || ticket->submitted ||
            month!=ticket->month || W(p,0x11A)!=ticket->source) continue;
        Obj task=((GetTask)(IMAGE+0x208A30))(p);
        if (!task || P(task,0)!=IMAGE+0x129BB48 || W(task,0x2A)!=ticket->source ||
            !taskTargets(task,destination)) continue;
        ticket->taskStart=I(task,0x60);
        ticket->task=task;
        ticket->submitted=1;
        logTransfer(r,p,51,ticket->source,target,date);
    }
}


Wide FrontierPostMoves(void) {
    Wide result=((Stage)(IMAGE+MovePostOrders))();
    if (TRANSFER) observeTasks(P(IMAGE,0x1FC91C0),0,0);
    return result;
}

// 1C90FA is the native move action's completion call. 2EEA40 dispatches the
// verified destination to 249B30, which commits station and location.
int FrontierComplete(Obj task,Obj destination) {
    int follows=TRANSFER && task && destination && P(task,0)==IMAGE+0x129BB48 &&
        taskTargets(task,destination);
    Obj root=P(IMAGE,0x1FC91C0);
    if (follows) observeTasks(root,0,0);
    int result=((Arrival)(IMAGE+0x2EEA40))(task,destination);
    if (follows && result && root==P(IMAGE,0x1FC91C0)) observeTasks(root,task,destination);
    return result;
}
