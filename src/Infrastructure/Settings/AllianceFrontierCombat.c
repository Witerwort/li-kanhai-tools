// Candidate order only. The native logic still chooses formations, commits orders and pays costs.
typedef unsigned char Byte;
typedef unsigned short Word;
typedef unsigned int Uint;
typedef unsigned __int64 Wide;
typedef Byte *Obj;
extern Byte __ImageBase;
#define IMAGE (&__ImageBase - (0x21DC000-0x1000))
#define W(p,k) (*(Word*)((p)+(k)))
#define I(p,k) (*(Uint*)((p)+(k)))
#define P(p,k) (*(Obj*)((p)+(k)))
#define CITY(i) P(root,0xDAA8+8*(i))
#define NORMAL(i) ((Uint)((i)-1)<45)
#include "AllianceWire.h"

typedef int (*ReadAt)(Obj,int);
typedef int (*Reigning)(Obj,int,int);
typedef int (*Mapped)(Obj,Obj);
typedef int (*Idle)(Obj,Obj,int);
typedef int (*Hostile)(int,int);
typedef Obj (*Context)(Obj);
typedef Byte (*GetObject)(Obj,Uint,Obj*,int);
typedef void (*NativeDefend)(Obj,Obj,Obj,Obj,int);
typedef void (*NativeSort)(Obj,int,int,int,int,int);
typedef void (*NativeSiegeSort)(Obj,Uint,int);

#define forceOf ((ReadAt)(IMAGE+MoveForceOf))
#define actualTown ((ReadAt)(IMAGE+MoveActualTown))
#define reigning ((Reigning)(IMAGE+MoveReigning))
#define mapped ((Mapped)(IMAGE+MoveMapped))
#define notAssigned ((Idle)(IMAGE+MoveNotAssigned))
#define hostile ((Hostile)(IMAGE+0x299A40))
#define canUseFormation ((ReadAt)(IMAGE+0x20F810))
#define RETURNS ((volatile History*)(IMAGE+0x21C8400))

static Obj listHead(Obj list) {
    Obj key=P(list,8), rows=P(IMAGE,0x201C350);
    if (!key || !rows) return 0;
    Uint index=I(key,0);
    return index<I(IMAGE,0x201C380) ? P(rows,index*8u):0;
}

static int unitForce(Obj root,Obj unit) {
    Obj base=P(root,0x7DF60);
    Wide offset=(Wide)unit-(Wide)base;
    if (!base || !offset || (offset&511) || offset>500*512 ||
        P(root,0x7DF60+offset/64)!=unit || P(unit,0)!=IMAGE+0x123E288 || !unit[0x10]) return 0;
    int id=W(unit,0x12);
    if (!id || id>5200) return 0;
    Obj p=P(root,0x148+8*id);
    if (!p || !mapped(root,p) || W(p,0x10)!=id || (Uint)(p[0x11E]-1)>=4) return 0;
    return forceOf(root,p[0x118]);
}

static int matchesReturn(Obj root,int person,int host,int enemy,int city,Uint latest) {
    Uint count=latest<512?latest:512;
    for (Uint n=0;n<count;n++) {
        Uint seq=latest-n,index=(seq-1)&511;
        volatile Outcome *r=RETURNS->rows+index;
        if (r->seq!=seq || r->person!=person) continue;
        if (r->host!=host || !reigning(root,host,((volatile Word*)(RETURNS+1))[index])) return 0;
        if (r->winner==enemy && reigning(root,enemy,r->ruler)) return 1;
        return city && (Uint)city==r->event>>26;
    }
    return 0;
}

static int sameFormation(Obj first,Obj candidate,Uint mask) {
    for (int kind=1;kind<=20;kind++) {
        if ((mask&(1u<<kind)) && canUseFormation(first,kind) && !canUseFormation(candidate,kind)) return 0;
    }
    return 1;
}

// Exactly one target is provided. A town is an attack target and a unit is the actual selected attacker.
void FrontierPrefer(Obj head,Obj town,Obj unit,Uint modeMask) {
    Obj root=P(IMAGE,0x1FC91C0);
    if (!root || !P(root,0x148) || !head || (town==0)==(unit==0) ||
        RETURNS->magic!=0x334D4348 || RETURNS->pad[0]!=4) return;
    Uint latest=RETURNS->latest;
    if (!latest) return;
    Obj first=P(head,0),calendar=P(root,0x85130);
    if (!calendar || !first || !mapped(root,first)) return;
    int source=W(first,0x11A);
    if (source<1 || source>46 || !actualTown(root,source)) return;
    int host=forceOf(root,CITY(source)[0x30]);
    if (!NORMAL(host) || calendar[0x3A]==host) return;
    int city=0,enemy=0;
    if (town) {
        if (P(town,0)!=IMAGE+0x129FD10) return;
        city=W(town,0x4E);
        if (city<1 || city>46 || !actualTown(root,city) || CITY(city)!=town) return;
        enemy=forceOf(root,town[0x30]);
    } else enemy=unitForce(root,unit);
    if (!NORMAL(enemy) || enemy==host || !hostile(host,enemy) || !hostile(enemy,host)) return;

    Obj node=head, nextPreferred=head;
    for (int n=0;n<1650 && node;n++,node=P(node,8)) {
        Obj p=P(node,0);
        if (!p || !mapped(root,p) || (Uint)(p[0x11E]-2)>=3 || W(p,0x196)&0x2001 ||
            W(p,0x11A)!=source || W(p,0x11C)!=source || forceOf(root,p[0x118])!=host ||
            !matchesReturn(root,W(p,0x10),host,enemy,city,latest) || !notAssigned(root,p,1) ||
            !sameFormation(first,p,modeMask)) continue;
        if (node!=nextPreferred) {
            // Keep the native list links and both groups' relative order.
            Obj previous=p, end=P(node,8);
            for (Obj next=nextPreferred;next!=end;next=P(next,8)) {
                Obj displaced=P(next,0);
                P(next,0)=previous;
                previous=displaced;
            }
        }
        nextPreferred=P(nextPreferred,8);
    }
}

void FrontierDefend(Obj node,Obj state,Obj scope,Obj frame,int top) {
    if (!top && I(node,0x28)==2 && I(node,0x2C)==1 && I(node,0x30)==0x5A6AF2F3 &&
        I(node,0x40)==0x7EE148F5 && scope) {
        Obj variables=((Context)(IMAGE+0xAF7660))(scope),list=0,enemy=0;
        GetObject get=(GetObject)(IMAGE+0xA26280);
        if (variables && get(variables,0x5A6AF2F3,&list,0) && list &&
            get(variables,0xFEAE5325,&enemy,0) && enemy) FrontierPrefer(listHead(list),0,enemy,0);
    }
    ((NativeDefend)(IMAGE+0x53B20))(node,state,scope,frame,top);
}

static Uint formationMask(int kind) {
    return (Uint)(kind-1)<20 ? 1u<<kind:0;
}

void FrontierSortAttack(Obj list,int mode,int a,int b,int c,int d,Obj command) {
    ((NativeSort)(IMAGE+0xC59D0))(list,mode,a,b,c,d);
    if (command) FrontierPrefer(listHead(list),P(command,0x60),0,
        formationMask(a)|formationMask(b)|formationMask(c)|formationMask(d));
}

void FrontierSortSiege(Obj table,Uint key,int formation,Obj command) {
    ((NativeSiegeSort)(IMAGE+0x1FC00))(table,key,formation);
    Obj rows=P(table,0x10);
    if (command && rows && key<I(IMAGE,0x201C380))
        FrontierPrefer(P(rows,key*8u),P(command,0x60),0,(1u<<7)|(1u<<14));
}
