#include "LegionNotice.h"
#include <string.h>
#include <uchar.h>

enum
{
    RootGlobal = 0x1FC91C0, Calendar = 0x85130, ForceTable = 0xDCA0, PersonTable = 0x148,
    CorpsTable = 0xDE40, AnchorTable = 0x6D808, LogTable = 0x795B8, LogTableType = 0x12A0AD0,
    TownTable = 0xDAA8, TownType = 0x129FD10,
    ForceType = 0x129FE58, PersonType = 0x12A00D0, CorpsType = 0x129FEC8,
    MaxLogSlots = 2001, MaxFirstText = 55
};

/* The focus entry takes its fourth parameter in XMM3. The payload has no CRT. */
const int _fltused = 0x9875;

static const uint8_t *pointer(const uint8_t *base, size_t offset)
{
    const uint8_t *value;
    memcpy(&value, base + offset, sizeof(value));
    return value;
}

static uint16_t word(const uint8_t *base, size_t offset)
{
    uint16_t value;
    memcpy(&value, base + offset, sizeof(value));
    return value;
}

static uint16_t identitySlot(uint64_t id, enum LegionObjectKind kind, unsigned int maximum)
{
    uint16_t slot = (uint16_t)(id >> 32);
    return (id >> 48) == (uint64_t)kind && (uint32_t)id && slot && slot <= maximum ? slot : 0;
}

static const uint8_t *table(const LegionNativeView *view, size_t offset, uint16_t slot, uint32_t type)
{
    const uint8_t *value = pointer(view->root, offset + slot * sizeof(void *));
    return value && pointer(value, 0) == view->image + type ? value : NULL;
}

int LegionNativeNoticeVisible(const LegionNativeView *view, const LegionNotice *notice)
{
    if (!view || !notice || !view->image || !view->root || !view->current ||
        !view->current(view->context) || view->concluded || view->turn != notice->turn ||
        pointer(view->image, RootGlobal) != view->root ||
        (notice->kind != LegionNoticeSplit && notice->kind != LegionNoticeSuccessor &&
            notice->kind != LegionNoticePublicationFault)) return 0;
    const uint8_t *calendar = pointer(view->root, Calendar);
    if (!calendar) return 0;
    /* The normal viewer's force is selected by 2F1820 from this byte.
       Force zero is not an intelligence grant for an observer. */
    uint16_t player = calendar[0x3A];
    unsigned int maxForce = LEGION_NATIVE_SLOTS - 1;
    uint16_t oldForce = identitySlot(notice->oldForce, LegionForceObject, maxForce);
    uint16_t newForce = identitySlot(notice->newForce, LegionForceObject, maxForce);
    if (!player || player > maxForce || (player != oldForce && player != newForce)) return 0;
    const uint8_t *force = table(view, ForceTable, player, ForceType);
    return force && word(force, 0x10);
}

static size_t copyName(char16_t *out, const uint8_t *person)
{
    size_t length = 0;
    for (size_t base = 0x12; base <= 0x24; base += 0x12)
        for (size_t i = 0; i < 16; i += 2)
        {
            uint16_t c = word(person, base + i);
            if (!c) break;
            if (c >= 0x20 && c != 0x7F) out[length++] = (char16_t)c;
        }
    return length;
}

int LegionNativeNoticePublish(const LegionNativeView *view, const LegionNotice *notice)
{
    if (!LegionNativeNoticeVisible(view, notice)) return 0;
    const uint8_t *calendar = pointer(view->root, Calendar);
    uint16_t ruler = identitySlot(notice->newRuler, LegionPersonObject, 6000);
    const uint8_t *person = ruler ? table(view, PersonTable, ruler, PersonType) : NULL;
    if (!person || word(person, 0x10) != ruler || person[0x11E] != 1) return 0;
    uint16_t corps = person[0x118];
    if (!corps || corps >= LEGION_NATIVE_SLOTS) return 0;
    const uint8_t *division = table(view, CorpsTable, corps, CorpsType);
    int succession = notice->kind == LegionNoticeSuccessor;
    uint16_t force = identitySlot(succession ? notice->oldForce : notice->newForce,
        LegionForceObject, LEGION_NATIVE_SLOTS - 1);
    if (!force || !division || division[0x10] != force) return 0;
    uint16_t base = succession ? word(person, 0x11A) :
        identitySlot(notice->capital, LegionTownObject, LEGION_WORLD_TOWNS);
    if (!base || base > 61) return 0;
    const uint8_t *anchor = pointer(view->root, AnchorTable + base * sizeof(void *));
    uint16_t tile = anchor ? word(anchor, 0x10) : 0;
    if (!tile || tile > 0xBD0F) return 0;
    uint16_t oldIndex = word(calendar, 0x165A);
    if (oldIndex >= MaxLogSlots) return 0;
    uint16_t newIndex = (uint16_t)((oldIndex + 1u) % MaxLogSlots);
    const uint8_t *record = table(view, LogTable, newIndex, LogTableType);
    if (!record) return 0;
    char16_t message[MaxFirstText] = {0};
    size_t length = copyName(message, person);
    const char16_t *suffix = u"率军团举兵独立。";
    if (succession) suffix = u"继任君主。";
    else if (notice->kind == LegionNoticePublicationFault) suffix = u"已建国，显示复核失败，本局停发。";
    if (!length) return 0;
    for (size_t j = 0; suffix[j] && length + 1 < MaxFirstText; ++j) message[length++] = suffix[j];
    if (!LegionNativeNoticeVisible(view, notice) || calendar != pointer(view->root, Calendar) ||
        oldIndex != word(calendar, 0x165A)) return 0;
    typedef const void *(*LogContext)(void);
    typedef const uint8_t *(*Publish)(const void *, int, int, int, int, int,
        const char16_t *, const char16_t *, int, int, int, int);
    const void *logContext = ((LogContext)(view->image + 0x160BF0))();
    if (!logContext) return 0;
    uint32_t nativeDay;
    memcpy(&nativeDay, calendar + 0x450, sizeof(nativeDay));
    ((Publish)(view->image + 0x835140))(logContext, 1, corps, tile, 1, (int)nativeDay,
        message, u"", ruler, 1, 1, 0);
    return word(calendar, 0x165A) == newIndex &&
        !memcmp(record + 0x14, message, (length + 1) * sizeof(*message));
}

typedef enum { MessagePerson, MessageForce, MessageTown } MessageArgumentKind;
typedef struct { MessageArgumentKind kind; uint16_t id, index; } MessageArgument;

static const char16_t *formatDialogue(const uint8_t *image, int message,
    const MessageArgument *arguments, size_t count)
{
    typedef void *(*GetContext)(void);
    typedef char16_t *(*AcquireText)(void *);
    typedef void (*Reset)(void *);
    typedef void (*Bind)(void *, int, int);
    typedef const void *(*Find)(void *, int);
    typedef void (*Format)(void *, char16_t *, size_t, const void *, const void *);
    void *builder = (void *)(image + 0x18CBF00);
    const uint8_t *vtable = pointer(builder, 0);
    if (!vtable || !pointer(vtable, 8)) return NULL;
    void *pool = ((GetContext)(image + 0x3A6540))();
    if (!pool) return NULL;
    char16_t *text = ((AcquireText)(image + 0x1C0860))(pool);
    if (!text) return NULL;
    ((Reset)(image + 0x2D4B40))(builder);
    for (size_t i = 0; i < count; ++i)
    {
        const MessageArgument *arg = &arguments[i];
        const uint32_t bind[] = { 0x2D73A0, 0x2D7100, 0x2D70B0 };
        ((Bind)(image + bind[arg->kind]))(builder, arg->id, arg->index);
    }
    const void *pattern = ((Find)pointer(vtable, 8))(builder, message);
    void *formatter = ((GetContext)(image + 0x187750))();
    if (!pattern || !formatter) return NULL;
    ((Format)(image + 0x1884F0))(formatter, text, 0x1000, image + 0x1296C1C, pattern);
    return *text ? text : NULL;
}

static uint16_t witness(const LegionNativeView *view, uint64_t handle, uint16_t owner)
{
    uint16_t id = identitySlot(handle, LegionPersonObject, 6000);
    const uint8_t *person = id ? table(view, PersonTable, id, PersonType) : NULL;
    if (!person || word(person, 0x10) != id || person[0x11E] < 3 || person[0x11E] > 4) return 0;
    uint8_t corps = person[0x118];
    const uint8_t *division = corps && corps < LEGION_NATIVE_SLOTS ?
        table(view, CorpsTable, corps, CorpsType) : NULL;
    return division && division[0x10] == owner ? id : 0;
}

static int publishFoundingReport(const LegionNativeView *view, int corps, int cell, int portrait,
    const char16_t *title, const char16_t *detail)
{
    if (!title || !detail || !*title || !*detail || !view->current(view->context)) return 0;
    const uint8_t *calendar = pointer(view->root, Calendar);
    if (!calendar) return 0;
    uint16_t index = word(calendar, 0x165A);
    if (index >= MaxLogSlots) return 0;
    uint16_t next = (uint16_t)((index + 1u) % MaxLogSlots);
    if (!table(view, LogTable, next, LogTableType)) return 0;
    typedef const void *(*LogContext)(void);
    typedef void (*Publish)(const void *, int, int, int, int, int,
        const char16_t *, const char16_t *, int, int, int, int);
    const void *logger = ((LogContext)(view->image + 0x160BF0))();
    if (!logger || !view->current(view->context) || calendar != pointer(view->root, Calendar) ||
        index != word(calendar, 0x165A)) return 0;
    uint32_t date;
    memcpy(&date, calendar + 0x450, sizeof(date));
    ((Publish)(view->image + 0x835140))(logger, 1, corps, cell, 1, (int)date, title, detail,
        portrait, 1, 1, 0);
    return word(calendar, 0x165A) == next;
}

static int copyReportTitle(char16_t *copy, const char16_t *title)
{
    if (!title) return 0;
    for (size_t i = 0; i < MaxFirstText; ++i)
    {
        copy[i] = title[i];
        if (!copy[i]) return i != 0;
    }
    return 0;
}

void LegionNativeLogFounding(const LegionNativeView *view, const LegionNotice *notice, uint64_t responder)
{
    enum { Narrator = 5012 };
    if (!view->current(view->context)) return;
    const uint8_t *image = view->image;
    uint16_t chief = identitySlot(notice->newRuler, LegionPersonObject, 6000);
    uint16_t capital = identitySlot(notice->capital, LegionTownObject, LEGION_WORLD_TOWNS);
    uint16_t founded = identitySlot(notice->newForce, LegionForceObject, LEGION_NATIVE_SLOTS - 1);
    uint16_t source = identitySlot(notice->oldForce, LegionForceObject, LEGION_NATIVE_SLOTS - 1);
    uint16_t oldChief = identitySlot(notice->oldRuler, LegionPersonObject, 6000);
    if (!chief || !capital || !oldChief || !LegionOrdinaryForceSlot(founded) ||
        !LegionOrdinaryForceSlot(source) || source == founded) return;
    const uint8_t *person = table(view, PersonTable, chief, PersonType);
    const uint8_t *force = table(view, ForceTable, founded, ForceType);
    const uint8_t *original = table(view, ForceTable, source, ForceType);
    const uint8_t *town = table(view, TownTable, capital, TownType);
    if (!person || word(person, 0x10) != chief || person[0x11E] != 1 ||
        !force || word(force, 0x10) != chief || !original || word(original, 0x10) != oldChief ||
        !town || town[0x69] || word(town, 0x4E) != capital) return;
    uint8_t corps = person[0x118];
    const uint8_t *division = corps && corps < LEGION_NATIVE_SLOTS ?
        table(view, CorpsTable, corps, CorpsType) : NULL;
    if (!division || division[0x10] != founded || town[0x30] != corps) return;
    typedef const void *(*NativeObject)(const void *);
    typedef int (*NativeIndex)(const void *);
    if (((NativeObject)(image + 0x20BBB0))(force) != division ||
        ((NativeIndex)(image + 0x20B020))(division) != corps) return;
    int cell = ((NativeIndex)(image + 0x20AD00))(town);
    if (cell < 0 || cell >= 48400 || !view->current(view->context)) return;

    const uint8_t *calendar = pointer(view->root, Calendar);
    if (!calendar) return;
    uint8_t player = calendar[0x3A];
    const uint8_t *viewer = player && player < LEGION_NATIVE_SLOTS ?
        table(view, ForceTable, player, ForceType) : NULL;
    uint16_t viewerRuler = viewer ? word(viewer, 0x10) : 0;
    uint16_t speaker = viewer ? word(viewer, 0x52) : 0;
    const uint8_t *viewerPerson = viewerRuler && viewerRuler <= 6000 ?
        table(view, PersonTable, viewerRuler, PersonType) : NULL;
    const uint8_t *speakerPerson = speaker && speaker <= 6000 ?
        table(view, PersonTable, speaker, PersonType) : NULL;
    if (!viewerPerson || word(viewerPerson, 0x10) != viewerRuler || viewerPerson[0x11E] != 1)
        viewerRuler = oldChief;
    if (!speakerPerson || word(speakerPerson, 0x10) != speaker) speaker = Narrator;

    char16_t title[MaxFirstText];
    const MessageArgument opening[] = { { MessagePerson, chief, 0 }, { MessageForce, source, 0 },
        { MessageTown, capital, 0 } };
    const MessageArgument narrative[] = { { MessagePerson, speaker, 0 }, { MessagePerson, viewerRuler, 1 },
        { MessagePerson, chief, 2 }, { MessageTown, capital, 0 }, { MessageForce, founded, 0 } };
    if (!copyReportTitle(title, formatDialogue(image, 23724, opening, 3))) return;
    const char16_t *detail = formatDialogue(image, 21033, narrative, 5);
    if (!publishFoundingReport(view, corps, cell, speaker, title, detail)) return;

    uint16_t following = witness(view, responder, founded);
    if (!following || !view->current(view->context)) return;
    const MessageArgument response[] = { { MessageForce, source, 0 }, { MessagePerson, following, 0 },
        { MessagePerson, chief, 1 } };
    const MessageArgument responseDetail[] = { { MessagePerson, Narrator, 0 },
        { MessagePerson, viewerRuler, 1 }, { MessagePerson, following, 2 },
        { MessagePerson, chief, 3 }, { MessageForce, source, 0 } };
    if (!copyReportTitle(title, formatDialogue(image, 23738, response, 3))) return;
    detail = formatDialogue(image, 21050, responseDetail, 5);
    publishFoundingReport(view, corps, cell, Narrator, title, detail);
}

void LegionNativePresentFounding(const LegionNativeView *view, const LegionNotice *notice,
    uint64_t responder, uint64_t refuser)
{
    const uint8_t *image = view->image;
    uint16_t chief = identitySlot(notice->newRuler, LegionPersonObject, 6000);
    uint16_t capital = identitySlot(notice->capital, LegionTownObject, LEGION_WORLD_TOWNS);
    uint16_t founded = identitySlot(notice->newForce, LegionForceObject, LEGION_NATIVE_SLOTS - 1);
    uint16_t source = identitySlot(notice->oldForce, LegionForceObject, LEGION_NATIVE_SLOTS - 1);
    if (!chief || !capital || !LegionOrdinaryForceSlot(founded) ||
        !LegionOrdinaryForceSlot(source) || source == founded || !view->current(view->context)) return;

    const uint8_t *person = table(view, PersonTable, chief, PersonType);
    const uint8_t *force = table(view, ForceTable, founded, ForceType);
    const uint8_t *oldForce = table(view, ForceTable, source, ForceType);
    const uint8_t *town = table(view, TownTable, capital, TownType);
    if (!person || word(person, 0x10) != chief || person[0x11E] != 1 ||
        !force || word(force, 0x10) != chief || !oldForce ||
        !town || town[0x69] || word(town, 0x4E) != capital) return;
    uint8_t corps = town[0x30];
    const uint8_t *division = corps && corps < LEGION_NATIVE_SLOTS ?
        table(view, CorpsTable, corps, CorpsType) : NULL;
    if (!division || division[0x10] != founded || person[0x118] != corps) return;

    typedef int (*Unavailable)(void);
    typedef const void *(*GetContext)(void);
    typedef const void *(*GetModalOwner)(const void *);
    typedef int (*TownCell)(const void *);
    typedef void (*Focus)(int, int, void *, float);
    typedef void (*Portrait)(int, const char16_t *);
    typedef void (*Narration)(const char16_t *, int);
    typedef void (*Effect)(const void *, int, float);
    typedef int (*IsPlayerForce)(const void *);
    typedef void (*BeginScene)(const void *, int);
    typedef void (*EndScene)(const void *);
    const uint8_t *presentation = pointer(image, 0x1FCF548);
    uint32_t busy = 0;
    if (presentation) memcpy(&busy, presentation + 0x158, sizeof(busy));
    if (busy || ((Unavailable)(image + 0x2F55B0))() || !pointer(image, 0x1A37F10)) return;
    const void *sceneManager = ((GetContext)(image + 0xF450))();
    if (!sceneManager || !((GetModalOwner)(image + 0x509150))(sceneManager) ||
        !((GetContext)(image + 0xF4E0))()) return;
    int cell = ((TownCell)(image + 0x20AD00))(town);
    if (cell < 0 || cell >= 48400 || !view->current(view->context)) return;

    _Alignas(16) uint8_t camera[0x40] = { 0 };
    float zoom;
    memcpy(&zoom, image + 0x123EAEC, sizeof(zoom));
    ((Focus)(image + 0x2A9630))(cell, 500, camera, zoom);
    if (!view->current(view->context)) return;
    const void *audio = pointer(image, 0x201D900);
    int sourcePlayer = ((IsPlayerForce)(image + 0x210B30))(oldForce);
    if (audio) ((Effect)(image + 0x3B3170))(audio, sourcePlayer ? 7 : 8, 0.0f);
    MessageArgument opening[] = { { MessagePerson, chief, 0 }, { MessageForce, source, 0 } };
    const char16_t *text = formatDialogue(image, 23717, opening, 2);
    if (!text || !view->current(view->context)) return;
    ((Portrait)(image + 0x1D5070))(chief, text);
    if (!view->current(view->context)) return;

    const uint8_t *scene = ((GetContext)(image + 0x3EC640))();
    const uint8_t *sceneContext = scene ? pointer(scene, 0x1A8) : NULL;
    uint32_t alreadyActive = 0;
    if (sceneContext) memcpy(&alreadyActive, sceneContext + 0x168, sizeof(alreadyActive));
    if (!sceneContext || alreadyActive) return;
    MessageArgument narrative[] = { { MessagePerson, chief, 0 }, { MessageForce, source, 0 },
        { MessageTown, capital, 0 } };
    if (!view->current(view->context) || scene != ((GetContext)(image + 0x3EC640))()) return;
    audio = pointer(image, 0x201D900);
    if (audio) ((Effect)(image + 0x3B3170))(audio, 0x15, 0.0f);
    ((BeginScene)(image + 0x3FE1D0))(scene, 0x18);
    uint32_t ownsPresentation = 0;
    if (scene != ((GetContext)(image + 0x3EC640))() || sceneContext != pointer(scene, 0x1A8)) return;
    memcpy(&ownsPresentation, sceneContext + 0x168, sizeof(ownsPresentation));
    if (ownsPresentation != 1) return;
    text = formatDialogue(image, 23723, narrative, 3);
    if (text && view->current(view->context)) ((Narration)(image + 0x1D4D70))(text, 0);
    if (scene == ((GetContext)(image + 0x3EC640))() && sceneContext == pointer(scene, 0x1A8))
        ((EndScene)(image + 0x3EC930))(scene);
    if (!view->current(view->context)) return;

    uint16_t following = witness(view, responder, founded);
    if (following)
    {
        MessageArgument response[] = { { MessagePerson, following, 0 }, { MessagePerson, chief, 1 } };
        text = formatDialogue(image, sourcePlayer ? 23725 : 23739, response, 2);
        if (text && view->current(view->context)) ((Portrait)(image + 0x1D5070))(following, text);
    }
    if (!view->current(view->context)) return;
    uint16_t refusing = witness(view, refuser, source);
    uint16_t oldRuler = identitySlot(notice->oldRuler, LegionPersonObject, 6000);
    if (refusing && oldRuler && word(oldForce, 0x10) == oldRuler)
    {
        MessageArgument refusal[] = { { MessagePerson, refusing, 0 }, { MessagePerson, oldRuler, 1 },
            { MessagePerson, chief, 2 } };
        text = formatDialogue(image, 23761, refusal, 3);
        if (text && view->current(view->context)) ((Portrait)(image + 0x1D5070))(refusing, text);
    }
}
