// 曲海简中 2.7 / 2.8。执行在游戏线程，按一次出征记账，不扩展存档。
typedef unsigned char Byte;
typedef unsigned short Word;
typedef unsigned int Uint;
typedef unsigned __int64 Wide;
typedef Byte *Obj;
typedef int (*One)(Obj);
typedef int (*Two)(int,int);
typedef int (*Chance)(int,int);
typedef Wide (*Strike)(int,int,int,int,int);
typedef Wide (*Event)(Obj,Obj,Obj);
typedef Wide (*Effect)(Obj,int,Obj,Obj,Obj);
typedef int (*Power)(Obj,int);
typedef int (*Ability)(Obj,int,int);
typedef void (*Collect)(Obj,int,int*,int,int);
typedef Wide (*Morale)(Obj,int,Obj,int,int);
typedef Wide (*Defeat)(Obj,Obj,Obj,int,int);
typedef Wide (*Confuse)(Obj,Obj,int,int,Obj,Wide,int);
typedef Wide (*ReadWorld)(Obj,Obj,int);
extern Byte __ImageBase;
int _fltused;
#define W(p,k) (*(Word*)((p)+(k)))
#define I(p,k) (*(int*)((p)+(k)))
#define P(p,k) (*(Obj*)((p)+(k)))
#define MIN(x,y) ((x)<(y)?(x):(y))
#define MAX(x,y) ((x)>(y)?(x):(y))
#define HEADER (&__ImageBase+0xf00)
#define IMAGE (HEADER-I(HEADER,16))
#define ROOT P(IMAGE,0x1fc91c0)
#define CALL(type,rva) ((type)(IMAGE+(rva)))
#define COUNT 501
#define TYPE 27
enum { Reflect=6, IronWall, BloodBattle, Unrivaled, Decapitate, Surprise, Redirect, Victory, Demoralize, LastPlan };
#ifdef KHB_LEGACY_CUT
typedef struct { int lead,initial,day,hits,start,cut,dead,marked; Byte attackers[63]; } Expedition;
#else
typedef struct { int lead,initial,day,hits,start,dead,marked; } Expedition;
typedef struct { Obj src,dst,a,b; int troops,code; } PendingCut;
#endif
typedef struct {
    int victories[256], executing, echo, rolled, lucky, passed;
    Uint sequence;
    int adjusted;
    Obj root, calendar, injured;
    Expedition units[COUNT];
    int reserve[COUNT], transferCount;
    int faction[COUNT], indirectWinner[COUNT];
    Uint cast, lastHit[COUNT];
    int victoriesBeforeCast;
    struct {int target,source,amount,attacker;} queue[COUNT];
#ifndef KHB_LEGACY_CUT
    PendingCut *pending;
#endif
} World;
#define STATE ((World*)(HEADER+0x8000))
_Static_assert(sizeof(World)<0x20000,"battle state");
#ifndef KHB_LEGACY_CUT
// 旧短码按 50% 解析。长码末两位表示概率，00 表示必定。
static int cutBase(int code) { return code<100 ? code : code/100; }
static int cutChance(int code) { return code<100 ? 50 : code%100 ? code%100 : 100; }
static int cutRank(int code) { return 101*cutBase(code)+cutChance(code); }
#endif
// 独立算术，计算中用整数截断，禁止无符号回绕。a,b 按各分支注释传入。
__declspec(noinline) int BattleRule(int id,int value,int a,int b) {
    int n;
    if (id==LastPlan) {
        if (value<11 || value>99 || !(value%10)) return 0;
        return a==0 ? value/10 : value%10;
    }
#ifndef KHB_LEGACY_CUT
    if (id==Decapitate) {
        if (value<1 || value>9999) return 0;
        value=cutBase(value);
    }
#endif
    if (value<1 || value>100) return id==IronWall ? b : 0;
    if (id==Reflect) return a*value/100;
    if (id==IronWall) return MIN(b,MAX(1,a*value/100));
    if (id==BloodBattle) return a>b && a>0 ? MIN(8,(a-b)*10/a)*value : 0;
    if (id==Unrivaled) return MIN(4,a)*value;
    if (id==Decapitate) {
#ifdef KHB_LEGACY_CUT
        n=value+MAX(-6,MIN(6,a/5));
#else
        n=value+MAX(-2,MIN(2,a/15));
#endif
        return b>1 ? MIN(b-1,MAX(1,n)) : 0;
    }
    if (id==Surprise) return a<value;
    if (id==Redirect) return MIN(b,a*value/100);
    if (id==Victory) return MIN(10,a)*value;
    if (id==Demoralize) return MIN(b,MIN(8,a*value/5000));
    return 0;
}
static int day(void) {
    Obj calendar=P(ROOT,0x85130);
    return calendar ? I(calendar,0x34) : 0;
}
static Obj unit(int id) {
    if ((Uint)(id-1)>=500) return 0;
    Obj root=ROOT;
    Obj p=P(root,0x7df60+id*8);
    return p && p==P(root,0x7df60)+512*id && P(p,0)==IMAGE+0x123e288 && p[0x10]==1 ? p:0;
}
static int slot(Obj p) {
    if (!p) return 0;
    Wide diff=(Wide)p-(Wide)P(ROOT,0x7df60);
    if (diff>500*512 || (diff&511)) return 0;
    int id=(int)(diff/512);
    return unit(id)==p ? id:0;
}
static int force(Obj u) {
    int id=CALL(One,0x20a2d0)(u);
    return (Uint)id<255 ? id:0;
}
static int enemies(int a,int b) {
    return a>0 && b>0 && a<255 && b<255 && a!=b && CALL(Two,0x299a40)(a,b);
}
static int live(Obj p) {
    return p && W(p,0x16)>0 && p[0x1a] && !CALL(One,0x2107c0)(p);
}
static Obj leader(Obj p) {
    int id=W(p,0x12);
    if (!id || id>6000) return 0;
    Obj person=P(ROOT,0x148+8*id);
    return person && W(person,0x10)==id && CALL(One,0x2f21f0)(person) ? person:0;
}
static int get(int *v,int key) {
    int id=HEADER[32+key-Reflect];
    return id && id<=118 ? v[id] : 0;
}
// 两路原生效果收集都在各自条件成立后进入这里。分段编码不能按普通效果相加。
void BattleCollect(int *v,int id,int value) {
    if (id) for (int key=Reflect;key<=LastPlan;key++) {
        if (HEADER[32+key-Reflect]!=id) continue;
#ifndef KHB_LEGACY_CUT
        if (key==Decapitate) {
            if (value<1 || value>9999) return;
            int prev=v[id];
            if (prev<1 || prev>9999 || cutRank(value)>cutRank(prev) ||
                (cutRank(value)==cutRank(prev) && value>prev)) v[id]=value;
            return;
        }
#endif
        if (key==LastPlan ? !BattleRule(key,value,0,0) : (value<1 || value>100)) return;
        if (!v[id] || (key==IronWall ? value<v[id] : value>v[id])) v[id]=value;
        return;
    }
    v[id]+=value;
}
static int roll(int chance,Obj p) {
    int seed=(int)(++STATE->sequence*3571u+W(p,0x12));
    return CALL(Chance,0x3a9e40)(chance,seed);
}
static void effects(Obj u,int *v) {
    CALL(Collect,0x243de0)(u,0,v,0,0);
}
static int effect(Obj u,int key) {
    int v[119];
    int id=HEADER[32+key-Reflect];
    if (!id || id>118) return 0;
    CALL(Collect,0x243de0)(u,id,v,0,0);
    return v[id];
}
void BattleReset(void) {
    volatile Byte *bytes=(volatile Byte*)STATE;
    for (int i=0;i<(int)sizeof(World);++i) bytes[i]=0;
}
Wide BattleLoad(Obj stream,Obj out,int len) {
    BattleReset();
    return CALL(ReadWorld,0x3a8c90)(stream,out,len);
}
#ifndef KHB_LEGACY_DAILY
// 日期低 24 位为年、月，高字节为日。游戏按 11 日和 21 日分旬。
// KHB3 的旧版每日扣体力记录仅保留用于还原。
static int hitPeriod(int stamp) {
    Uint date=(Uint)stamp>>24;
    return (stamp&0xffffff) | (date<11 ? 0 : date<21 ? 1<<24 : 2<<24);
}
#else
// 仅为识别及还原已安装的 KHB1/KHB2 重建旧程序。
#define hitPeriod(stamp) (stamp)
#endif
static void clearDay(Expedition *e,int today) {
#ifdef KHB_LEGACY_DAILY
    e->day=today;
    e->cut=e->hits=0;
#else
    if (hitPeriod(e->day)!=hitPeriod(today)) e->hits=0;
    e->day=today;
#ifdef KHB_LEGACY_CUT
    e->cut=0;
#endif
#endif
#ifdef KHB_LEGACY_CUT
    for (int j=0;j<63;j++) ((volatile Byte*)e->attackers)[j]=0;
#endif
}
static void start(Expedition *e,Obj p,int faction,int today) {
    int id=(int)(e-STATE->units);
    STATE->faction[id]=faction;
    STATE->indirectWinner[id]=0;
    STATE->lastHit[id]=0;
    e->lead=W(p,0x12);
    e->initial=W(p,0x16);
    e->start=STATE->victories[faction];
    e->dead=e->marked=0;
#ifndef KHB_LEGACY_DAILY
    e->hits=0; // 同旬重新出征或更换主将也从零层开始。
#endif
    clearDay(e,today);
}
void BattleStart(Obj p) {
    int id=slot(p);
    if (id) start(&STATE->units[id],p,force(p),day());
}
static Expedition *track(int id,Obj p,int faction) {
    Expedition *e=&STATE->units[id];
    int today=day();
    if (!e->initial || e->lead!=W(p,0x12) || (e->dead && W(p,0x16) && p[0x1a]))
        start(e,p,faction,today);
    if (e->day!=today) clearDay(e,today);
    return e;
}
Wide BattleRound(Obj manager) {
    World *w=STATE;
    Obj root=ROOT;
    if (w->root && (w->root!=root || w->calendar!=P(root,0x85130))) BattleReset();
    w->root=root; w->calendar=P(root,0x85130);
    for (int id=1;id<COUNT;id++) {
        Obj p=unit(id);
        if (!p) { w->units[id].initial=0; continue; }
        if (W(p,0x16)) track(id,p,force(p));
    }
    return CALL(One,0x161de0)(manager);
}
// 攻军浮点计算的最后一步。只看已有的被击层数，避免面板预览改变战斗状态。
float BattleAttack(Obj p,float attack,int valid,int *v) {
    if (!valid || !HEADER[32+Unrivaled-Reflect]) return attack;
    int id=slot(p);
    if (!id) return attack;
    Expedition *e=&STATE->units[id];
    if (!e->hits || hitPeriod(e->day)!=hitPeriod(day()) || e->lead!=W(p,0x12)) return attack;
    int bonus=BattleRule(Unrivaled,get(v,Unrivaled),e->hits,0);
    if (!bonus) return attack;
    return attack*(float)(100+bonus)/100.0f;
}
static int damage(Obj src, Obj dst,int base,int *att,int *def) {
    int side=force(src);
    Expedition *a=track(slot(src),src,side);
    Expedition *b=track(slot(dst),dst,force(dst));
    int wins=STATE->executing ? STATE->victoriesBeforeCast:STATE->victories[side];
    int boost=BattleRule(BloodBattle,get(att,BloodBattle),a->initial,W(src,0x16))+
        BattleRule(Victory,get(att,Victory),MAX(0,wins-a->start),0);
    if (!boost && !get(def,IronWall)) return base;
    int scaled=MIN(65535,base*(100+boost)/100);
    return BattleRule(IronWall,get(def,IronWall),b->initial,scaled);
}
#ifdef KHB_LEGACY_CUT
static void cut(Obj src,Obj dst,int base) {
    if (base<=0) return;
    int attacker=slot(src);
    Expedition *e=&STATE->units[slot(dst)];
    Byte *seen=e->attackers+(attacker>>3), mask=(Byte)(1<<(attacker&7));
    if ((*seen&mask) || e->cut>=30) return;
    Obj a=leader(src), b=leader(dst);
    if (!a || !b) return;
    int diff=CALL(Ability,0x20ce70)(a,1,0xfff)-CALL(Ability,0x20ce70)(b,1,0xfff);
    int n=BattleRule(Decapitate,base,diff,b[0x129]);
    n=MIN(n,30-e->cut);
    if (n<=0) return;
    b[0x129]-=(Byte)n; e->cut+=n; *seen|=mask; e->marked=1;
}
#else
// 原生扣兵或兑换未生效后的补扣都可能直接进入灭队。以本次普通段
// 实际造成的兵力减少为准，在灭队读取体力之前消费，未命中也不复抽。
static void finishCut(Obj dst) {
    PendingCut *hit=STATE->pending;
    if (!hit || !hit->code || hit->dst!=dst || W(dst,0x16)>=hit->troops) return;
    int code=hit->code;
    hit->code=0;
    Obj a=hit->a, b=hit->b;
    int target=slot(dst);
    if (!target || !a || !b || b[0x129]<=1 || leader(hit->src)!=a || leader(dst)!=b) return;
    int chance=cutChance(code);
    if (chance<100 && !roll(chance,hit->src)) return;
    int diff=CALL(Ability,0x20ce70)(a,1,0xfff)-CALL(Ability,0x20ce70)(b,1,0xfff);
    int n=BattleRule(Decapitate,code,diff,b[0x129]);
    if (n<=0) return;
    b[0x129]-=(Byte)n;
    STATE->units[target].marked=1;
}
#endif
static void confuse(Obj p,int cell,int side,int code) {
    int distance=BattleRule(LastPlan,code,0,0);
    if (!distance) return;
    int duration=BattleRule(LastPlan,code,1,0)*4;
    for (int i=1;i<COUNT;i++) {
        Obj target=unit(i);
        if (target==p || !live(target) || !enemies(side,force(target)) ||
            CALL(Two,0x27c620)(cell,W(target,0x2a))>distance) continue;
        CALL(Confuse,0x2bbc40)(target,p,0,duration,0,*(Wide*)(IMAGE+0x18ea8d8),0);
    }
}
// 原生负伤代码走到此处才表示场景、名品和 053 三道保护均没有拦截。
int BattleInjury(Obj person) {
    if (person && person==STATE->injured) STATE->passed=1;
    return CALL(One,0x20fcd0)(person);
}
static int cityOwner(Obj city) {
    if (!city || !CALL(One,0x2f21f0)(city)) return 0;
    Obj root=ROOT;
    for (int i=1;i<=61;i++) {
        Obj mapped=i<=51 ? P(root,0xdaa8+8*i) : P(root,0xdc48+8*(i-51));
        if (mapped==city) return ((One)P(P(city,0),0xb0))(city);
    }
    return 0;
}
// 只接入兵尽和士气溃败的直接与排队结算。剧情/主动撤消不在这些来源里。
Wide BattleDefeat(Obj dst,Obj src,Obj city,int reason,int extra) {
    int id=slot(dst), other=slot(src);
    Defeat original=CALL(Defeat,0x234150);
    if (reason!=1 || !id || (W(dst,0x16) && dst[0x1a]) || STATE->units[id].dead)
        return original(dst,src,city,reason,extra);
    int loser=force(dst), winner=other ? force(src):cityOwner(city);
    if (!winner) winner=STATE->indirectWinner[id];
    if (!enemies(loser,winner)) return original(dst,src,city,reason,extra);
    Expedition *e=track(id,dst,loser);
#ifndef KHB_LEGACY_CUT
    if (!STATE->executing) finishCut(dst);
#endif
    int v[119]; effects(dst,v);
    int plan=get(v,LastPlan);
    Obj p=leader(dst);
    int injury=p?p[0x198]:3, hp=p?p[0x129]:100;
    int chance=hp<=10?75:hp<=30?50:hp<=60?25:0;
    int checked=e->marked && !v[53] && injury<3 && chance>0;
    e->dead=1;
    confuse(dst,W(dst,0x2a),loser,plan);
    STATE->injured=checked?p:0;
    STATE->passed=0;
    Wide result=original(dst,src,city,reason,extra);
    STATE->injured=0;
    if (checked && STATE->passed && p && p[0x11e]!=9 && p[0x198]==injury && CALL(One,0x2f21f0)(p)
        && roll(chance,dst)) p[0x198]=(Byte)(injury+1);
    STATE->victories[winner]++;
    return result;
}
// 已分摊的兵损直接走灭队入口，避免触发第二次反震、斩首、借刀或额外 089。
static void indirect(int target,int origin,int n) {
    Obj dst=unit(target);
    if (!live(dst) || n<=0 || target==origin) return;
    int troops=W(dst,0x16);
    W(dst,0x16)=(Word)MAX(0,troops-n);
    if (!W(dst,0x16)) {
        typedef void (*Finish)(int,int,int,int);
        // 反震和范围分摊的原部队可能已先被移出。只保留本次出征的势力归属供延迟击破使用。
        STATE->indirectWinner[target]=STATE->faction[origin];
        CALL(Finish,0x166110)(TYPE,target,unit(origin)?TYPE:255,origin);
    }
}
static int findOther(Obj dst,Obj attacker) {
    int best=0, range=3, capacity=0, owner=force(dst);
    for (int i=1;i<COUNT;i++) {
        Obj candidate=unit(i);
        if (candidate==dst || candidate==attacker || !live(candidate)) continue;
        int distance=CALL(Two,0x27c620)(W(dst,0x2a),W(candidate,0x2a));
        int n=W(candidate,0x16)-STATE->reserve[i];
        if (n<=0 || (Uint)distance>2 || distance>range ||
            (distance==range && capacity>=n) || !enemies(owner,force(candidate))) continue;
        best=i; range=distance; capacity=n;
    }
    return best;
}
static int redirect(Obj src,Obj dst,int n,int ratio) {
    World *w=STATE;
    if (!ratio || w->transferCount>=COUNT) return n;
    int id=findOther(dst,src);
    if (!id) return n;
    int take=BattleRule(Redirect,ratio,n,W(unit(id),0x16)-w->reserve[id]);
    if (take>0) {
        int i=w->transferCount++;
        w->queue[i].target=id;
        w->queue[i].source=slot(dst);
        w->queue[i].attacker=slot(src);
        w->queue[i].amount=take;
        w->reserve[id]+=take;
    }
    return n-take;
}
static void flush(void) {
    World *w=STATE;
    for (int i=0;i<w->transferCount;i++) {
        int id=w->queue[i].target;
        w->reserve[id]=0;
        Obj p=unit(id);
        int paid=0;
        if (live(p)) paid=MIN(W(p,0x16),w->queue[i].amount);
        indirect(id,w->queue[i].source,paid);
        // 同一范围战法可能先消耗承接队的兵力，不能把未承接部分抹掉。
        if (paid<w->queue[i].amount)
            indirect(w->queue[i].source,w->queue[i].attacker,w->queue[i].amount-paid);
    }
    w->transferCount=0;
}
// 实扣士气受 013、上限及已有 089 影响。只为实际扣掉的点数折减兵损。
static void settle(Obj src, Obj dst,int source,int target,int troops,int damageTaken,int points,int reflect) {
#ifndef KHB_LEGACY_CUT
    // 士气归零导致的溃败清兵、反弹均不属于这次普攻。仅补回未兑换的
    // 兵损时短暂恢复候选，在反弹可能移除攻击者之前完成扣体力判定。
    PendingCut *balance=STATE->pending;
    STATE->pending=0;
#endif
    int spent=0;
    if (points && live(dst)) {
        int prev=dst[0x1a];
        Obj info=CALL(Obj (*)(Obj),0x67390)(src);
        CALL(Morale,0x249180)(dst,-points,info,1,1);
        spent=MIN(points,MAX(0,prev-dst[0x1a]));
        if (spent<points && live(dst)) {
#ifndef KHB_LEGACY_CUT
            if (!STATE->executing && balance && balance->code && balance->dst==dst && balance->src==src) {
                balance->troops=W(dst,0x16);
                STATE->pending=balance;
            }
#endif
            indirect(target,source,(points-spent)*50);
#ifndef KHB_LEGACY_CUT
            finishCut(dst);
            STATE->pending=0;
#endif
        }
    }
    int loss=MIN(troops,damageTaken-spent*50);
    if (loss>0) {
        Expedition *def=&STATE->units[target];
        // 同一发动下的第二伤害槽与奇谋追击只算一次受击。
        if (!STATE->executing || !STATE->cast || STATE->lastHit[target]!=STATE->cast) {
            if (def->hits<4) def->hits++;
            if (STATE->executing) STATE->lastHit[target]=STATE->cast;
        }
        int back=BattleRule(Reflect,reflect,loss,0);
        if (back>0) indirect(source,target,back);
    }
#ifndef KHB_LEGACY_CUT
    STATE->pending=balance;
#endif
}
#ifdef KHB_LEGACY_CUT
Wide BattleNormal(Obj manager,Obj pair,Obj damageInfo) {
#else
static Wide normalEvent(Obj manager,Obj pair,Obj damageInfo) {
#endif
    Event original=CALL(Event,0x166590);
    Obj from=P(pair,0), to=pair+8;
    if (!from || I(from,4)!=TYPE || I(to,4)!=TYPE) {
        Wide fallback=original(manager,pair,damageInfo);
        flush();
        return fallback;
    }
    int source=W(from,0),target=W(to,0);
    Obj src=unit(source), dst=unit(target);
    if (!live(src) || !live(dst) || !enemies(force(src),force(dst))) {
        Wide fallback=original(manager,pair,damageInfo);
        flush();
        return fallback;
    }
    int att[119],def[119];
    effects(src,att); effects(dst,def);
    int normal=W(damageInfo,0x20), special=W(damageInfo,0x22);
    int troops=W(dst,0x16);
    normal=damage(src,dst,normal,att,def);
#ifdef KHB_LEGACY_CUT
    if (normal>0) cut(src,dst,get(att,Decapitate));
#endif
    int combined=MIN(troops,normal+special);
    int points=BattleRule(Demoralize,get(att,Demoralize),combined,dst[0x1a]);
    int remain=combined-points*50;
    // 未触发兑换时保留原始过量伤害和两段数据。全部兑换时不让 166590 补扣 1 兵。
    W(damageInfo,0x20)=(Word)(points?MIN(remain,normal):normal);
    if (points) W(damageInfo,0x22)=(Word)(remain-W(damageInfo,0x20));
    int fullyConverted=points && !remain;
    if (!remain) for (int i=0;i<STATE->transferCount;i++)
        if (STATE->queue[i].source==target) fullyConverted=1;
#ifndef KHB_LEGACY_CUT
    // 合并伤害优先保留普通段。只有普通段大于零才设候选，纯战法、
    // 原生零伤补 1 兵、反弹与转移均不参与。嵌套调用各自独立。
    int code=get(att,Decapitate);
    PendingCut hit;
    if (normal>0 && !STATE->executing && code>0 && code<=9999) {
        hit.src=src; hit.dst=dst; hit.a=leader(src); hit.b=leader(dst);
        hit.troops=troops; hit.code=code;
        STATE->pending=&hit;
    }
#endif
    Wide result=fullyConverted ? 8 : original(manager,pair,damageInfo);
#ifndef KHB_LEGACY_CUT
    finishCut(dst);
#endif
    settle(src,dst,source,target,troops,combined,points,get(def,Reflect));
#ifndef KHB_LEGACY_CUT
    STATE->pending=0;
#endif
    flush();
    return result;
}
#ifndef KHB_LEGACY_CUT
Wide BattleNormal(Obj manager,Obj pair,Obj damageInfo) {
    PendingCut *outer=STATE->pending;
    STATE->pending=0;
    Wide result=normalEvent(manager,pair,damageInfo);
    STATE->pending=outer;
    return result;
}
#endif
int BattlePower(Obj tactic,int index) {
    int power=CALL(Power,0x15f260)(tactic,index);
    return STATE->echo ? power/2:power;
}
Wide BattleCast(Obj manager,Obj record,Obj ctx) {
    STATE->cast++;
    STATE->rolled=0;
    STATE->lucky=0;
    return CALL(Event,0x16a280)(manager,record,ctx);
}
// 同一次战法可有两项效果，多个目标。只重算伤害分支，不重施异常状态。
Wide BattleTactic(Obj ctx,int index,Obj targets,Obj units,Obj cities) {
    Effect original=CALL(Effect,0x168690);
    World *w=STATE;
    Obj src=P(ctx,0x10);
    if (w->executing || !slot(src) || !live(src)) return original(ctx,index,targets,units,cities);
    w->executing=1;
    if (!w->rolled) {
        w->rolled=1;
        w->victoriesBeforeCast=w->victories[force(src)];
        int chance=effect(src,Surprise);
        w->lucky=chance>0 && ((chance>=100) || roll(chance,src));
    }
    Wide result=original(ctx,index,targets,units,cities);
    if (w->lucky && live(src)) {
        w->echo=1;
        original(ctx,index,targets,units,cities);
        w->echo=0;
    }
    w->executing=0;
    if (I(ctx,0x30)) flush();
    return result;
}
// 168C6C 前主格未提交，走 +22h 汇总，其余目标在 168C97 直接提交。
int BattleSegment(Obj ctx,Obj dst,int amount,int kind) {
    STATE->adjusted=0;
    if (!STATE->executing || kind!=TYPE || amount<=0 || !slot(dst) || !live(dst)) return amount;
    Obj src=P(ctx,0x10);
    if (!slot(src) || !live(src) || !enemies(force(src),force(dst))) return amount;
    int att[119],def[119]; effects(src,att); effects(dst,def);
    int hit=damage(src,dst,amount,att,def);
    if (get(def,Redirect)>0 && !I(ctx,0x30) && W(dst,0x2a)==I(ctx,0x20)) {
        int allowed=MIN(hit,W(dst,0x16));
        int reduced=redirect(src,dst,allowed,get(def,Redirect));
        if (reduced<allowed) hit=reduced;
    }
    STATE->adjusted=STATE->echo || hit!=amount;
    return hit;
}
// 原生 161AFA 只写回低 16 位。仅对新增行为修改过的段避免累积回绕。
int BattleAggregate(int previous,int hit) {
    int total=previous+hit;
    return STATE->adjusted ? MIN(65535,total):total;
}
Wide BattleDirect(int kind,int id,int amount,int from,int source) {
    Strike original=CALL(Strike,0x16a750);
    if (!STATE->executing || kind!=TYPE || from!=TYPE || amount<=0)
        return original(kind,id,amount,from,source);
    Obj src=unit(source), dst=unit(id);
    if (!live(src) || !live(dst) || !enemies(force(src),force(dst))) return original(kind,id,amount,from,source);
    int def[119]; effects(dst,def);
    int troops=W(dst,0x16);
    int hit=redirect(src,dst,MIN(troops,amount),get(def,Redirect));
    int points=BattleRule(Demoralize,effect(src,Demoralize),hit,dst[0x1a]);
    int applied=!points && hit==MIN(troops,amount) ? amount:hit-points*50;
    Wide result=applied ? original(kind,id,applied,from,source) : 0;
    settle(src,dst,source,id,troops,hit,points,get(def,Reflect));
    return result;
}
