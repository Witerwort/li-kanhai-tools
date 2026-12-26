// 从末城走当前地图。城市间计一跳，连续关隘不重复计数。无主城可以经过。
static Obj location(Obj root,int id) {
#ifdef ALLIANCE_RECOGNIZED
    if (id<=51) return actualTown(root,id) && activeNode(root,CITY(id),id)?CITY(id):0;
#else
    if (id<=51) return actualTown(root,id)?CITY(id):0;
#endif
    Obj g=P(root,0xDC48+8*(id-51));
    return g && P(g,0)==IMAGE+0x12A0138 && W(g,0x4E)==id && !g[0x69] &&
        activeNode(root,g,id) ? g:0;
}

FRONTIER_LINK int distanceMap(Obj root,int origin,Byte *distance) {
    volatile Wide edges[62];
    Wide active=0;
#ifdef ALLIANCE_FRONTIER
    Wide front=0;
    int maxHops=origin>0?PARAM(1,3):1;
#endif
    for (int i=1;i<=61;i++) { ((volatile Byte*)distance)[i]=255; edges[i]=0; }
    for (int i=1;i<=61;i++) {
        Obj node=location(root,i);
        if (!node) continue;
        active|=(Wide)1<<i;
#ifdef ALLIANCE_FRONTIER
        if (origin==i || (origin<0 && i<=46 && forceOf(root,node[0x30])==-origin)) {
            distance[i]=0;
            front|=(Wide)1<<i;
        }
#endif
        for (int j=0;j<10;j++) {
            int other=node[0x58+j];
            if (!other || other==i) continue;
#ifdef ALLIANCE_RECOGNIZED
            if (other>61) continue;
#else
            if (other>61) return 0;
#endif
            edges[i]|=(Wide)1<<other;
            edges[other]|=(Wide)1<<i;
        }
    }
    // 每次从一层城市出发，先求经有效关隘可到的城市集合，再推进一层。
#ifndef ALLIANCE_FRONTIER
    distance[origin]=0;
    Wide front=(Wide)1<<origin;
    for (int hop=1;front && hop<=PARAM(1,3);hop++) {
#else
    for (int hop=1;front && hop<=maxHops;hop++) {
#endif
        Wide reach=0;
        for (int i=1;i<=51;i++) if (front&((Wide)1<<i)) reach|=edges[i];
        Wide before;
        do {
            before=reach;
            for (int i=52;i<=61;i++) if (active&reach&((Wide)1<<i)) reach|=edges[i];
        } while (before!=reach);
        front=0;
        for (int i=1;i<=51;i++) if ((active&reach&((Wide)1<<i)) && distance[i]==255) {
            distance[i]=(Byte)hop;
            front|=(Wide)1<<i;
        }
    }
    return 1;
}

// 保存的是城市，不按势力归并。每人重新排除厌恶并在合格城市中选一座。
typedef struct {
    Byte distance[62], cities[46], forces[46];
    Word kings[46]; int count;
#ifdef ALLIANCE_FRONTIER
    Byte border[62];
    int weight;
#endif
} Destinations;
static int targets(Obj root,Fall *f,Destinations *dest) {
    dest->count=0;
#ifdef ALLIANCE_RECOGNIZED
    if (!location(root,f->city)) { f->reason=46; return 0; }
#endif
    if (!distanceMap(root,f->city,dest->distance)) return 0;
#ifdef ALLIANCE_FRONTIER
    Obj enemy=FORCE(f->winner);
    dest->weight=TUNING(0);
    if (dest->weight>1 && enemy==f->victor && reigning(root,f->winner,f->king))
        distanceMap(root,-f->winner,dest->border);
    else dest->weight=1;
#endif
    for (int city=1;city<=46;city++) {
        if (!actualTown(root,city)) continue;
        int host=forceOf(root,CITY(city)[0x30]);
        if (host==f->loser) return 0;
        if (dest->distance[city]==255 || city==f->city || !NORMAL(host) || host==f->winner ||
            !FORCE(host) || !districtAt(root,city,host)) continue;
        Word ruler=W(FORCE(host),0x10);
        if (!reigning(root,host,ruler)) continue;
        int i=dest->count++;
        dest->cities[i]=(Byte)city; dest->forces[i]=(Byte)host; dest->kings[i]=ruler;
        trace(f,38,0,host,city,dest->distance[city],ruler);
    }
    return 1;
}

#ifdef ALLIANCE_COMPANIONS
static int likes(Obj a,int other) {
    for (int i=0;i<8;i++) if (W(a,0xF8+i*2)==other) return 1;
    return 0;
}
#ifdef ALLIANCE_FRONTIER
#define RELATION(rank,original) (rank)
#define CITY_WEIGHT(index,original) TUNING(11+index)
#else
#define RELATION(rank,original) (original)
#define CITY_WEIGHT(index,original) (original)
#endif
static int relation(Obj a,Obj b) {
    int x=W(a,0x10),y=W(b,0x10);
    int oath=W(a,0xF4);
    if (W(a,0xF2)==y || W(b,0xF2)==x || (oath && oath<=6000 && oath==W(b,0xF4))) return RELATION(4,90);
    for (int k=0xEC;k<=0xEE;k+=2) {
        int parent=W(a,k);
        if (parent==y || W(b,k)==x || (parent && parent<=5200 && parent==W(b,k))) return RELATION(3,80);
    }
    int sum=likes(a,y)+likes(b,x);
    return sum==2?RELATION(2,70):sum?RELATION(1,40):0;
}

// 半倍为一个权重单位。只在可投奔城市内寻找仍在当地任职的同伴。
__declspec(noinline) static int choose(Obj root,Fall *f,Destinations *dest,Obj p,Route *route) {
    volatile Byte index[47];
    Byte weight[46];
    for (int i=0;i<47;i++) index[i]=0;
    for (int i=0;i<dest->count;i++) {
        int king=dest->kings[i];
        weight[i]=0;
        if (dislikes(p,king) || !reigning(root,dest->forces[i],king)) continue;
        index[dest->cities[i]]=(Byte)(i+1);
        weight[i]=likes(p,king) || likes(P(root,0x148+8*king),W(p,0x10))?CITY_WEIGHT(0,6):2;
    }
    int best=-1,priority=0;
    for (int slot=1;slot<=1650;slot++) {
        Obj b=PERSON(slot);
        int city=W(b,0x11A);
        if (city>46 || !index[city] || W(b,0x11C)!=city || !SERVING(b) || SPECIAL(b) || !mapped(root,b)) continue;
        int i=index[city]-1;
        if (forceOf(root,b[0x118])!=dest->forces[i]) continue;
        int strength=relation(p,b);
        if (f->seen[slot]==0xC0+city && f->old[slot]==W(b,0x10)) {
            if (strength>priority) { priority=strength; best=i; }
            if (weight[i]<CITY_WEIGHT(1,3)) weight[i]=CITY_WEIGHT(1,3);
        }
#ifdef ALLIANCE_FRONTIER
        int cityWeight=strength>=3?CITY_WEIGHT(2,8):strength?CITY_WEIGHT(3,4):0;
        if (cityWeight>weight[i]) weight[i]=(Byte)cityWeight;
#else
        if (strength>=RELATION(3,80)) weight[i]=CITY_WEIGHT(2,8);
        else if (strength && weight[i]<CITY_WEIGHT(3,4)) weight[i]=CITY_WEIGHT(3,4);
#endif
    }
    route->follow=0;
    if (best>=0) {
#ifdef ALLIANCE_FRONTIER
        int chance=TUNING(11-priority);
#else
        int chance=priority;
#endif
        int roll=draw(f,100);
        trace(f,47,p,dest->forces[best],dest->cities[best],chance,roll);
        if (roll<chance) { route->follow=1; return best; }
    }
    int chosen=-1;
    Uint total=0;
    for (int i=0;i<dest->count;i++) if (weight[i]) {
#ifdef ALLIANCE_FRONTIER
        if (dest->weight>1 && dest->border[dest->cities[i]]==1) weight[i]=(Byte)(weight[i]*dest->weight);
#endif
        total+=weight[i];
        if (draw(f,total)<weight[i]) chosen=i;
    }
    if (chosen>=0) trace(f,48,p,dest->forces[chosen],dest->cities[chosen],weight[chosen],total);
    return chosen;
}

__declspec(noinline) static int dispatch(Obj root,Fall *f,Destinations *dest,Word *order,int count) {
    Party parties[47];
    for (int i=1;i<=46;i++) ((volatile Party*)parties)[i].count=0;
    int sent=0;
    while (count && sent<f->limit && f->pending==2 && sameWorld(root,f)) {
        int pick=draw(f,count),slot=order[pick];
        order[pick]=order[--count];
        Obj p=PERSON(slot);
        Route route;
        int chosen=choose(root,f,dest,p,&route);
        if (chosen<0) { trace(f,39,p,0,0,0,0); continue; }
        int host=dest->forces[chosen],city=dest->cities[chosen];
        House home;
        home.town=city; home.ruler=dest->kings[chosen];
        int lead=p[0x124];
#ifdef ALLIANCE_FRONTIER
        int pct=TUNING(15+(lead>=70)+(lead>=80)+(lead>=90)+(lead>=100)+(lead>=110));
#else
        int pct=lead<70?60:lead<80?80:lead<90?100:lead<100?140:lead<110?180:200;
#endif
        route.slot=slot; route.host=host;
        route.men=PARAM(3,500)*pct/100; route.wounds=PARAM(4,1000)*pct/100;
        route.prison=f->seen[slot]==6?W(p,0x11A):0;
        if (f->seen[slot]==6 && !route.prison) continue;
        trace(f,40,p,host,city,dest->distance[city],0);
        trace(f,49,p,host,city,route.men,route.wounds);
        send(root,f,&home,&route);
        if (!f->pending || !sameWorld(root,f)) return sent;
        if (f->reason) trace(f,f->reason,p,host,city,0,0);
        else {
            f->seen[slot]=(Byte)(0xC0+city);
            registerArrival(root,parties+city,&home,&route);
        }
        if (!f->reason || f->reason==18) sent++;
    }
    for (int i=1;i<=46;i++) if (parties[i].count && f->pending==2 && sameWorld(root,f))
        announce(root,parties+i,i);
    return sent;
}
#else
static int choose(Fall *f,Destinations *dest,Obj p) {
    int count=0,chosen=-1;
    for (int i=0;i<dest->count;i++) {
        if (dislikes(p,dest->kings[i])) continue;
        if (!draw(f,++count)) chosen=i;
    }
    return chosen;
}

__declspec(noinline) static int dispatch(Obj root,Fall *f,Destinations *dest,Word *order,int count) {
    int sent=0;
    House homes[46];
    while (count && sent<f->limit && f->pending==2 && sameWorld(root,f)) {
        int pick=draw(f,count);
        int slot=order[pick];
        order[pick]=order[--count];
        Obj p=PERSON(slot);
        int chosen=choose(f,dest,p);
        if (chosen<0) { trace(f,39,p,0,0,0,0); continue; }
        int host=dest->forces[chosen], city=dest->cities[chosen];
        homes[host].town=city;
        homes[host].ruler=dest->kings[chosen];
        Route route;
        route.slot=slot; route.host=host; route.men=PARAM(3,500);
        route.prison=f->seen[slot]==6?W(p,0x11A):0;
        if (f->seen[slot]==6 && !route.prison) continue;
        trace(f,40,p,host,city,dest->distance[city],0);
        send(root,f,homes,&route);
        if (!f->pending || !sameWorld(root,f)) break;
        if (f->reason) trace(f,f->reason,p,host,city,0,0);
        // 原生入仕已经返回成功时，即使后续兵力核验失败也不得超额补抽。
        if (!f->reason || f->reason==18) sent++;
    }
    return sent;
}

#endif

__declspec(noinline) static int distribute(Obj root,Fall *f,Destinations *dest) {
    Word order[1651];
    int count=0;
    for (int i=1;i<=1650;i++) if (f->old[i] && (f->seen[i]==5 || f->seen[i]==6)) {
        Obj p=PERSON(i);
        if (f->seen[i]==6) {
            if (!escape(root,f,p,W(p,0x11A))) { trace(f,31,p,0,0,0,0); continue; }
            trace(f,32,p,0,0,0,0);
        } else trace(f,33,p,0,0,0,0);
        order[count++]=(Word)i;
    }
    return dispatch(root,f,dest,order,count);
}

__declspec(noinline) static void resolve(Obj root,Fall *f) {
    if (!sameWorld(root,f) || FORCE(f->loser)!=f->fallen || FORCE(f->winner)!=f->victor ||
        CITY(f->city)!=f->town || !reigning(root,f->winner,f->king) || !actualTown(root,f->city)) {
        finish(f,23); return;
    }
    int owner=forceOf(root,f->town[0x30]), ruler=W(f->fallen,0x10);
    if ((owner && owner!=f->loser && owner!=f->winner) || (ruler && ruler!=f->ruler) ||
        (f->elapsed && (ruler || owner!=f->winner))) { finish(f,23); return; }
    if (ruler) { note(f,6); return; }
    if (owner!=f->winner) { note(f,7); return; }
    Destinations dest;
#ifdef ALLIANCE_RECOGNIZED
    if (!targets(root,f,&dest)) { finish(f,f->reason==46?46:23); return; }
#else
    if (!targets(root,f,&dest)) { finish(f,23); return; }
#endif
    int waiting=0,ready=0,delayed=0;
    for (int i=1;i<=1650;i++) if (f->old[i] && f->seen[i]) {
        Obj p=PERSON(i);
        int wasDelayed=f->seen[i]==0x85;
        if ((f->elapsed && !wasDelayed) || score(p)<100*PARAM(0,80)) {
            f->seen[i]=0; trace(f,27,p,0,0,0,0); continue;
        }
        f->seen[i]=STATUS(p);
        int reason=0;
        if (STATUS(p)==6) {
            if (f->calendar[0x3A]==f->winner) { f->seen[i]=0; trace(f,11,p,0,0,0,0); continue; }
            if (!captive(root,p,W(p,0x11A),f->winner)) reason=11;
        } else if (STATUS(p)==5) {
            if (p[0x118]) reason=9;
            else if (W(p,0x196)&1) reason=8;
            else if (!notAssigned(root,p,f->elapsed!=0)) reason=34;
        } else reason=10;
        if (reason) {
            if (STATUS(p)==5 && (reason==8 || reason==9 || wasDelayed)) {
                f->seen[i]=0x85; delayed++;
            } else f->seen[i]|=0x40;
            trace(f,reason,p,0,0,0,0);
            waiting++;
        } else ready++;
    }
    f->limit=f->n*PARAM(2,60)/100;
    trace(f,13,0,0,0,dest.count,ready);
    if (!f->limit) { finish(f,28); return; }
    if (!dest.count) { finish(f,15); return; }
    if (waiting && f->attempt<4 && f->source!=4 && (!ready || (f->source<3 && f->attempt<3))) {
        f->carry=delayed && !ready;
        note(f,12); return;
    }
    if (waiting) note(f,22);
    if (!ready) { finish(f,29); return; }
    finish(f,distribute(root,f,&dest)?21:15);
}
