typedef struct {
    Uint serial, event, kind, day, attempt, source, city, loser, winner, n, q, held, limit;
    Uint person, status, corps, flags, home, location, value, host, town, count, extra;
    Word name[16];
} Trace;
typedef struct { Uint magic, latest, version, pad[29]; Trace rows[511]; } Journal;
typedef struct { Uint seq,event; Word person,ruler,commander; Byte host,winner; Uint date; } Outcome;
typedef struct { Uint magic,latest,epoch,pad[5]; Outcome rows[512]; } History;

// 赴边暂态与成功记录共享环槽。保留旧环和故国事件邮箱的原始布局。
typedef struct {
    union { struct { Word enemyKing, month; }; Uint taskStart; };
    Byte source, target, submitted, pad;
    Obj task;
} TransferTicket;
_Static_assert(sizeof(TransferTicket)==16,"Frontier ticket layout");
#define TRANSFER_TICKETS ((volatile TransferTicket*)(IMAGE+0x21DB400))
