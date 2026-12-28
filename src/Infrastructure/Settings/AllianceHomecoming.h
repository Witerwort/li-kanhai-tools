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

#ifdef ALLIANCE_CONVOY
static int distanceLimit(Obj root,int origin,Byte *distance,int maxHops) {
#else
FRONTIER_LINK int distanceMap(Obj root,int origin,Byte *distance) {
#endif
    volatile Wide edges[62];
    Wide active=0;
#ifdef ALLIANCE_FRONTIER
    Wide front=0;
#ifndef ALLIANCE_CONVOY
    int maxHops=origin>0?PARAM(1,3):1;
#endif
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

#ifdef ALLIANCE_CONVOY
FRONTIER_LINK int distanceMap(Obj root,int origin,Byte *distance) {
    return distanceLimit(root,origin,distance,origin>0?PARAM(1,3):1);
}
#endif

// 逐城保留路线与君主，选队时再检查各人的接收条件。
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
#ifdef ALLIANCE_CONVOY
    if (!distanceLimit(root,f->city,dest->distance,PARAM(1,3)+2)) return 0;
#else
    if (!distanceMap(root,f->city,dest->distance)) return 0;
#endif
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

#ifdef ALLIANCE_CONVOY
static int inclination(Obj p,int offset) {
    int value=(short)W(p,offset);
    return MAX(-20,MIN(20,value));
}

#ifdef ALLIANCE_DISPERSAL
static int ableToTravel(Obj root,Obj p) {
#else
static int ableToTravel(Journey *j,Obj root,Obj p) {
#endif
    int place=W(p,0x11A);
    return freeOfficer(root,p) && place && place==W(p,0x11C) && place<=46 &&
        actualTown(root,place)
#ifndef ALLIANCE_DISPERSAL
        && (!j || !dislikes(p,j->ruler))
#endif
        ;
}

static int absoluteDay(int date) {
    int month=(date>>16)&255,day=(Uint)date>>24;
    if (month<1 || month>12 || day<1 || day>30) return -1;
    return (date&65535)*360+(month-1)*30+day-1;
}

// 真实游戏日与旬一同推进。停读、换档与不连续日期都放弃旧旅程。
static void arrivals(Obj root) {
    TravelQueue *q=TRAVEL;
    Obj calendar=root?P(root,0x85130):0;
    Obj persons=root?P(root,0x148):0;
    Uint day=calendar?I(calendar,0x450):0,turn=calendar?I(calendar,0x454):0;
    int date=calendar?absoluteDay(I(calendar,0x34)):-1;
    int coherent=calendar && persons && date>=0 && q->root==root && q->persons==persons &&
        q->calendar==calendar && (Uint)date>=q->date && (Uint)date-q->date==day-q->day &&
        (Uint)date/10-q->date/10==turn-q->turn && day-q->day<=10;
    q->root=date>=0?root:0;
    q->calendar=calendar; q->persons=persons; q->date=date; q->day=day; q->turn=turn;
    for (int i=0;i<TRAVEL_GROUPS;i++) {
        Journey *j=q->groups+i;
        if (!coherent) j->count=0;
#ifdef ALLIANCE_PARTY_SIZE
        if (j->count>PARTY_SIZE) j->count=0;
#endif
        if (!j->count) continue;
#ifdef ALLIANCE_DISPERSAL
        Fall *f=0;
        int pending=0;
        for (int k=0;k<j->count;k++) {
            Traveler *t=j->members+k;
            int slot=t->slot;
            if (!slot) continue;
            Obj p=PERSON(slot);
            if (!ableToTravel(root,p) || W(p,0x10)!=t->person || W(p,0x11A)!=t->place ||
                !districtAt(root,t->town,t->host) || !reigning(root,t->host,t->ruler) || dislikes(p,t->ruler)) {
                t->slot=0;
                continue;
            }
            if ((Uint)date<t->due) { pending++; continue; }
            if (!f) for (int n=0;n<FALL_SLOTS;n++) if (!EVENTS->slots[n].pending) { f=EVENTS->slots+n; break; }
            if (!f) { pending++; continue; }
            t->slot=0;
            f->root=root; f->persons=persons; f->calendar=calendar; f->date=I(calendar,0x34);
            f->epoch=EVENTS->epoch; f->day=day; f->turn=turn; f->carry=f->elapsed=0;
            f->event=j->event; f->king=j->king; f->commander=j->commander;
            f->city=j->origin; f->winner=j->winner; f->source=2; f->attempt=0;
            f->loser=f->held=f->n=f->q=f->limit=0;
            f->old[slot]=t->person;
            House home;
            home.town=t->town; home.ruler=t->ruler;
            Route route;
            convoyRoute(root,&route,slot,t->host,0,0);
            send(root,f,&home,&route);
            if (!sameWorld(root,f)) return;
            if (f->reason) trace(f,f->reason,p,t->host,t->town,0,0);
            else {
                Party party;
                party.count=0;
                registerArrival(root,&party,&home,&route);
                if (party.count) announce(root,&party,home.town);
                if (!sameWorld(root,f)) return;
            }
        }
        if (!pending) j->count=0;
#else
        if (!districtAt(root,j->town,j->host) || !reigning(root,j->host,j->ruler)) {
            j->count=0;
            continue;
        }
        for (int k=0;k<j->count;k++) {
            Traveler *t=j->members+k;
            if (!t->slot) continue;
            Obj p=PERSON(t->slot);
            if (!ableToTravel(j,root,p) || W(p,0x10)!=t->person || W(p,0x11A)!=t->place)
                t->slot=0;
        }
        if ((Uint)date<j->due) continue;
        Fall *f=0;
        for (int k=0;k<FALL_SLOTS;k++) if (!EVENTS->slots[k].pending) { f=EVENTS->slots+k; break; }
        if (!f) continue;
        int count=j->count;
        Uint epoch=EVENTS->epoch;
        j->count=0;
        f->root=root; f->persons=persons; f->calendar=calendar; f->date=I(calendar,0x34);
        f->epoch=epoch; f->day=day; f->turn=turn; f->carry=f->elapsed=0;
        f->event=j->event; f->king=j->king; f->commander=j->commander;
        f->city=j->origin; f->winner=j->winner; f->source=2; f->attempt=0;
        f->loser=f->held=f->n=f->q=f->limit=0;
        House home;
        home.town=j->town; home.ruler=j->ruler;
        Party party;
        party.count=0;
        for (int k=0;k<count && sameWorld(root,f);k++) {
            Traveler *t=j->members+k;
            if (!t->slot) continue;
            Obj p=PERSON(t->slot);
            if (!ableToTravel(j,root,p) || W(p,0x10)!=t->person || W(p,0x11A)!=t->place) continue;
            f->old[t->slot]=t->person;
            Route route;
            convoyRoute(root,&route,t->slot,j->host,0,k!=0);
            send(root,f,&home,&route);
            if (!sameWorld(root,f)) return;
            if (!f->reason) registerArrival(root,&party,&home,&route);
            else trace(f,f->reason,PERSON(t->slot),j->host,j->town,0,0);
        }
        if (party.count && EVENTS->epoch==epoch) announce(root,&party,home.town);
#endif
    }
}

static void convoyRoute(Obj root, Route *route,int slot,int host,int prison,int follow) {
    int lead=PERSON(slot)[0x124];
    int pct=TUNING(15+(lead>=70)+(lead>=80)+(lead>=90)+(lead>=100)+(lead>=110));
    route->slot=slot; route->host=host; route->prison=prison; route->follow=follow;
    route->men=PARAM(3,500)*pct/100; route->wounds=PARAM(4,1000)*pct/100;
}

#ifdef ALLIANCE_DISPERSAL
static int affinityGap(int left,int right,int fallback) {
    if (left>=150 || right>=150) return fallback;
    int gap=left-right;
    if (gap<0) gap=-gap;
    return MIN(gap,150-gap);
}
#endif

static int affinity(Obj p,Obj king) {
#ifdef ALLIANCE_DISPERSAL
    int gap=affinityGap(p[0xF6],king[0xF6],75);
#else
    int gap=(int)p[0xF6]-king[0xF6];
    if (gap<0) gap=-gap;
    gap=p[0xF6]<150 && king[0xF6]<150?MIN(gap,150-gap):75;
#endif
    int bond=relation(p,king);
    return 75-gap+bond*14;
}

static int convoyTarget(Obj root,Fall *f,Destinations *d,Obj p,int farAllowed,Wide usedTown,Wide usedForce) {
#ifdef ALLIANCE_DISPERSAL
    int close=-1,closeScore=-32768,nearFit=-32768;
    short distantRank[46],distantFit[46];
#else
    int close=-1,remote=-1,closeScore=-32768,remoteScore=-32768,nearFit=-32768;
#endif
#ifdef ALLIANCE_DISPERSAL
    Uint total=0;
#endif
    int range=PARAM(1,3);
    int ambition=inclination(p,0x1B4),loyalty=inclination(p,0x1A4);
    volatile Byte cityRank[47];
    for (int i=0;i<=46;i++) cityRank[i]=0;
    for (int slot=1;slot<=1650;slot++) {
        Obj companion=PERSON(slot);
        int city=W(companion,0x11A);
        if (city<1 || city>46 || W(companion,0x11C)!=city || !SERVING(companion) ||
            SPECIAL(companion) || !mapped(root,companion) || !actualTown(root,city) ||
            companion[0x118]!=CITY(city)[0x30]) continue;
        int bond=relation(p,companion);
        if (f->seen[slot]==0xC0+city && PERSON_ID(f->old[slot])==W(companion,0x10)) {
            int prior=TUNING(12);
#ifndef ALLIANCE_DISPERSAL
            if (bond && draw(f,100)<TUNING(11-bond)) prior+=6;
#endif
            if (cityRank[city]<prior) cityRank[city]=(Byte)prior;
        }
        if (bond) {
            int relationWeight=TUNING(bond>=3?13:14);
            if (cityRank[city]<relationWeight) cityRank[city]=(Byte)relationWeight;
        }
    }
    for (int i=0;i<d->count;i++) {
        int king=d->kings[i],town=d->cities[i],host=d->forces[i],hops=d->distance[town];
#ifdef ALLIANCE_DISPERSAL
        distantFit[i]=-32768;
#endif
        if (dislikes(p,king) || !reigning(root,host,king)) continue;
        Obj receiver=P(root,0x148+8*king);
        int disagreement=inclination(receiver,0x1A4)-loyalty;
        if (disagreement<0) disagreement=-disagreement;
        int fit=affinity(p,receiver)-disagreement/2;
        int rank=fit-hops*9+cityRank[town];
        if (likes(p,king) || likes(receiver,W(p,0x10))) rank+=TUNING(11);
        if (!(usedForce&((Wide)1<<host))) rank+=16;
        if (!(usedTown&((Wide)1<<town))) rank+=9;
        if (d->weight>1 && d->border[town]==1) rank+=6*(d->weight-1);
        if (hops<=range) {
            if (fit>nearFit) nearFit=fit;
#ifdef ALLIANCE_DISPERSAL
            int weight=MAX(1,rank+16);
            if (usedTown&((Wide)1<<town)) weight=MAX(1,weight/2);
            if (usedForce&((Wide)1<<host)) weight=MAX(1,weight/2);
            total+=weight;
            if (draw(f,total)<(Uint)weight) close=i;
            if (rank>closeScore) closeScore=rank;
#else
            if (rank>closeScore) { close=i; closeScore=rank; }
#endif
        }
#ifdef ALLIANCE_DISPERSAL
        else { distantFit[i]=(short)fit; distantRank[i]=(short)rank; }
#else
        else if (fit>=45 && rank>remoteScore) { remote=i; remoteScore=rank; }
#endif
    }
#ifdef ALLIANCE_DISPERSAL
    if (farAllowed) {
        int remote=-1;
        total=0;
        for (int i=0;i<d->count;i++) {
            if (distantFit[i]<45 || distantFit[i]<nearFit+25 || distantRank[i]<closeScore+12) continue;
            int weight=MAX(1,distantRank[i]+16);
            total+=weight;
            if (draw(f,total)<(Uint)weight) remote=i;
        }
        if (remote>=0) {
            Obj ruler=P(root,0x148+8*d->kings[remote]);
            if ((int)draw(f,100)<MAX(5,MIN(60,20+ambition-loyalty/2+(relation(p,ruler)?12:0)))) return remote;
        }
    }
#else
    if (farAllowed && remote>=0 && remoteScore>=closeScore+12) {
        Obj ruler=P(root,0x148+8*d->kings[remote]);
        int fit=affinity(p,ruler);
        int disagreement=inclination(ruler,0x1A4)-loyalty;
        if (disagreement<0) disagreement=-disagreement;
        if (fit-disagreement/2>=nearFit+25 &&
            (int)draw(f,100)<MAX(5,MIN(60,20+ambition-loyalty/2+(relation(p,ruler)?12:0)))) return remote;
    }
#endif
    return close;
}

static int convoyMember(Obj root,Fall *f,Word *order,int count,Obj leader,int role,int king,int distant) {
    int index=-1,best=-32768;
    for (int i=0;i<count;i++) {
        int slot=order[i];
        if (!slot || !!(f->old[slot]&STAR)!=(role!=0)) continue;
        Obj p=PERSON(slot);
#ifdef ALLIANCE_DISPERSAL
        if (king && (dislikes(p,king) || (distant && !ableToTravel(root,p)))) continue;
#else
        if (king && (dislikes(p,king) || (distant && !ableToTravel(0,root,p)))) continue;
#endif
        int loyalty=inclination(p,0x1A4),ambition=inclination(p,0x1B4);
        int weight=(int)draw(f,40)+loyalty/2+(leader?-ambition/2:ambition);
        int bond=leader?relation(leader,p):0;
        if (bond && draw(f,100)<TUNING(11-bond)) weight+=bond*16;
        if (weight>best) { best=weight; index=i; }
    }
    if (index<0) return 0;
    int slot=order[index];
    order[index]=0;
    return slot;
}

__declspec(noinline) static int dispatch(Obj root,Fall *f,Destinations *d,Word *order,int count) {
    Wide usedTown=0,usedForce=0;
    int sent=0,stars=0,range=PARAM(1,3);
    for (int i=0;i<count;i++) if (f->old[order[i]]&STAR) stars++;
    if (!stars) return 0;
#ifdef ALLIANCE_LEADER_RATIO
    // 以 0.1% 为单位，零比例可抽零名。参数区紧邻正文末尾。
#ifdef ALLIANCE_DISPERSAL
    int minimum=W(IMAGE,0x21C03FC),maximum=W(IMAGE,0x21C03FE);
    if (minimum>maximum || maximum>1000) return 0;
    int lowest=minimum?MAX(1,f->q*minimum/1000):0;
    int highest=maximum?MAX(1,f->q*maximum/1000):0;
#else
    int minimum=W(IMAGE,0x21BF3FC),maximum=W(IMAGE,0x21BF3FE);
    if (minimum>maximum || maximum>1000) return 0;
    int lowest=minimum?MIN(f->limit,MAX(1,stars*minimum/1000)):0;
    int highest=maximum?MIN(f->limit,MAX(1,stars*maximum/1000)):0;
#endif
#else
    int lowest=MIN(f->limit,MAX(1,stars/8)),highest=MIN(f->limit,MAX(1,3*stars/8));
#endif
    int teams=lowest+(int)draw(f,highest-lowest+1);
#ifdef ALLIANCE_DISPERSAL
    teams=MIN(teams,MIN(stars,f->limit));
#endif
#ifdef ALLIANCE_PARTY_SIZE
#ifdef ALLIANCE_DISPERSAL
    int deputyMin=IMAGE[0x21C03F8],deputyMax=IMAGE[0x21C03F9];
    int ordinaryMin=IMAGE[0x21C03FA],ordinaryMax=IMAGE[0x21C03FB];
#else
    int deputyMin=IMAGE[0x21BF3F8],deputyMax=IMAGE[0x21BF3F9];
    int ordinaryMin=IMAGE[0x21BF3FA],ordinaryMax=IMAGE[0x21BF3FB];
#endif
    if (deputyMin>deputyMax || deputyMax>5 || ordinaryMin>ordinaryMax || ordinaryMax>10) return 0;
    int regulars=count-stars;
#endif
    while (teams-- && sent<f->limit && f->pending==2 && sameWorld(root,f)) {
        int slot=convoyMember(root,f,order,count,0,1,0,0);
        if (!slot) break;
        stars--;
        Obj leader=PERSON(slot);
        Journey *j=0;
        int now=absoluteDay(I(f->calendar,0x34));
#ifdef ALLIANCE_DISPERSAL
        if (now>=0 && TRAVEL->root==root && TRAVEL->calendar==f->calendar)
            for (int i=0;i<TRAVEL_GROUPS;i++) if (!TRAVEL->groups[i].count) { j=TRAVEL->groups+i; break; }
#else
        if (now>=0 && TRAVEL->root==root && TRAVEL->calendar==f->calendar && ableToTravel(0,root,leader))
            for (int i=0;i<TRAVEL_GROUPS;i++) if (!TRAVEL->groups[i].count) { j=TRAVEL->groups+i; break; }
        int chosen=convoyTarget(root,f,d,leader,j!=0,usedTown,usedForce);
        if (chosen<0) { trace(f,39,leader,0,0,0,0); continue; }
        int city=d->cities[chosen],host=d->forces[chosen],king=d->kings[chosen];
        int extra=d->distance[city]-range;
        if (extra<=0) j=0;
        House home;
        home.town=city; home.ruler=king;
        Party party;
        party.count=0;
#endif
#ifdef ALLIANCE_PARTY_SIZE
        int deputies=deputyMin,ordinary=ordinaryMin;
        if (deputyMax>deputyMin) deputies+=(int)draw(f,deputyMax-deputyMin+1);
        if (ordinaryMax>ordinaryMin) ordinary+=(int)draw(f,ordinaryMax-ordinaryMin+1);
        int wanted=deputies+ordinary;
#else
        int ordinary=2+(int)draw(f,3);
#endif
#ifdef ALLIANCE_DISPERSAL
        int passengers=0;
#else
        int before=sent,passengers=0;
#endif
        if (j) {
#ifdef ALLIANCE_DISPERSAL
            j->event=f->event; j->king=(Word)f->king; j->commander=(Word)f->commander;
            j->origin=(Byte)f->city; j->winner=(Byte)f->winner;
#else
            j->due=now+10*extra; j->event=f->event; j->ruler=(Word)king; j->king=(Word)f->king;
            j->commander=(Word)f->commander;
            j->origin=(Byte)f->city; j->winner=(Byte)f->winner; j->host=(Byte)host; j->town=(Byte)city;
#endif
        }
#ifdef ALLIANCE_PARTY_SIZE
        int leftDeputies=deputies,leftOrdinary=ordinary;
        for (int member=0;member<=wanted && sent<f->limit;member++) {
            int role=member==0?0:member<=deputyMin?1:member<=deputyMin+ordinaryMin?2:leftDeputies?1:2;
            if (role) {
                if (sent>=f->limit-teams) break;
                int aboveMinimum=member>deputyMin+ordinaryMin;
                if (aboveMinimum && sent+teams+MIN(stars-teams,teams*deputyMin)+
                    MIN(regulars,teams*ordinaryMin)>=f->limit) break;
                if (role==1) {
                    if (!leftDeputies) continue;
                    leftDeputies--;
                    if (stars<=teams || (aboveMinimum && stars-teams<=teams*deputyMin)) continue;
                } else {
                    if (!leftOrdinary) continue;
                    leftOrdinary--;
                    if (aboveMinimum && regulars<=teams*ordinaryMin) continue;
                }
#ifdef ALLIANCE_DISPERSAL
                slot=convoyMember(root,f,order,count,leader,role==1,0,0);
#else
                slot=convoyMember(root,f,order,count,leader,role==1,king,j!=0);
#endif
                if (!slot) continue;
                if (role==1) stars--;
                else regulars--;
            }
#else
        for (int role=0;role<=1+ordinary && sent<f->limit;role++) {
            if (role && sent>=f->limit-teams) break;
            if (role==1 && stars<=teams) continue;
            if (role) slot=convoyMember(root,f,order,count,leader,role==1,king,j!=0);
            if (!slot) { if (role==1) continue; break; }
            if (role==1) stars--;
#endif
            Obj p=PERSON(slot);
#ifdef ALLIANCE_DISPERSAL
            int chosen=convoyTarget(root,f,d,p,j && ableToTravel(root,p),usedTown,usedForce);
            if (chosen<0) {
                trace(f,39,p,0,0,0,0);
                if (!role) break;
                continue;
            }
            int city=d->cities[chosen],host=d->forces[chosen],king=d->kings[chosen];
            int extra=d->distance[city]-range;
            if (extra>0) {
                if (!j || passengers>=PARTY_SIZE) continue;
                Traveler *t=j->members+passengers++;
                t->slot=(Word)slot; t->person=(Word)PERSON_ID(f->old[slot]); t->place=W(p,0x11A);
                t->host=(Byte)host; t->town=(Byte)city; t->ruler=(Word)king; t->due=now+10*extra;
                trace(f,53,p,host,city,extra,t->due);
                trace(f,54,p,host,city,extra,role);
            } else {
                Party party;
                party.count=0;
                House home;
                home.town=city; home.ruler=king;
#else
            if (j) {
                Traveler *t=j->members+passengers++;
                t->slot=(Word)slot; t->person=(Word)PERSON_ID(f->old[slot]); t->place=W(p,0x11A);
                trace(f,53,p,host,city,extra,j->due);
#ifdef ALLIANCE_PARTY_SIZE
                trace(f,54,p,host,city,extra,role);
#endif
            } else {
#endif
                Route route;
                int prison=f->seen[slot]==6?W(p,0x11A):0;
                if (f->seen[slot]==6 && !prison) continue;
#ifdef ALLIANCE_DISPERSAL
                convoyRoute(root,&route,slot,host,prison,0);
#else
                convoyRoute(root,&route,slot,host,prison,role!=0);
#endif
                trace(f,40,p,host,city,d->distance[city],role);
                trace(f,49,p,host,city,route.men,route.wounds);
                send(root,f,&home,&route);
                if (!f->pending || !sameWorld(root,f)) return sent;
                if (f->reason) trace(f,f->reason,p,host,city,0,0);
                else {
                    f->seen[slot]=(Byte)(0xC0+city);
                    registerArrival(root,&party,&home,&route);
#ifdef ALLIANCE_DISPERSAL
                    if (party.count) announce(root,&party,city);
                    if (!sameWorld(root,f)) return sent;
#endif
                }
#ifdef ALLIANCE_DISPERSAL
                if (!role && f->reason) {
                    if (f->reason==18) sent++;
                    break;
                }
#endif
                if (f->reason && f->reason!=18) {
                    if (!role) break;
                    continue;
                }
            }
#ifdef ALLIANCE_DISPERSAL
            usedTown|=(Wide)1<<city; usedForce|=(Wide)1<<host;
#endif
            sent++;
        }
        if (j) j->count=(Byte)passengers;
#ifndef ALLIANCE_DISPERSAL
        if (party.count) announce(root,&party,city);
        if (sent>before) { usedTown|=(Wide)1<<city; usedForce|=(Wide)1<<host; }
#endif
    }
    return sent;
}
#else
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
#endif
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
#ifdef ALLIANCE_CONVOY
        if ((f->elapsed && !wasDelayed) || !!(f->old[i]&STAR)!=(score(p)>=100*PARAM(0,80))) {
#else
        if ((f->elapsed && !wasDelayed) || score(p)<100*PARAM(0,80)) {
#endif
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
