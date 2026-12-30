// NoCut for LEGO Star Wars: The Video Game (PC, USA/EU 1.0.0.2).
//
// One file for every build: NoCut+NoShips with -DNOSHIPS, NoCut+WithShips without. NoCut+SkipStatus, with
// -DSKIPSTATUS, is only the switch that turns on skipping status screens in the other two. See build.txt.
//
// The rules are coolestto's GameCube Nocuts, by way of Podrace's version of them for the Japanese PC game
// (https://github.com/ellierocks/podrace). The Player 2 fix, the Jedi Battle seeds, the new game camera pan and
// the title screen keys are from Joeyfordayz and Sonic7's NoCut 1.9.5, where they were found.
//
//   Cutscenes          The game can seek a scene to its end, with everyone where it leaves them. That is done on
//                      each scene's first frame, so nothing is played fast and no file of the game is edited.
//   From room to room  Just before the level switch reads which room to load, intros become the first room to
//                      play. With NoCut+SkipStatus loaded too, in Story an outro or a status screen becomes the
//                      next chapter. What the status screen would have given is given there and then, and none
//                      of the rooms in between load. Without it, an outro and one room of a skipped ship level
//                      load and end at once, and the status screen shows.
//   Each frame         The few rules that need to watch the game, on the game's own thread.
#include <windows.h>
#include <stdint.h>
#include <string.h>

// NoCut+SkipStatus sets this for the game it's loaded in. The other two look at it once the game is running, so it
// doesn't matter which loads first.
#define SKIP_STATUS "LSW_NOCUT_SKIPSTATUS"

#ifdef SKIPSTATUS
BOOL WINAPI DllMain(HINSTANCE dll, DWORD reason, void *unused)
{
    (void)unused;
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(dll);
        SetEnvironmentVariableA(SKIP_STATUS, "1");
    }
    return TRUE;
}
#else

#define VALUE(TYPE, ADDRESS) (*(TYPE volatile *)(ADDRESS))
#define GAME(RETURN, ADDRESS, ARGUMENTS) ((RETURN(__cdecl *) ARGUMENTS)(ADDRESS))

#define AREA VALUE(int, 0x771444)      // The room the game is in.
#define TARGET VALUE(int, 0x771448)    // The room to load next, or -1.
#define PREVIOUS VALUE(int, 0x77144c)  // The room before this one.
#define NEXT VALUE(int, 0x771450)      // The room this one leads to, or -1.
#define CHAPTER VALUE(int, 0x7721b8)   // The diner puts you at the door of the one you came from. -1 for none.
#define WIPE VALUE(int, 0x79bd90)      // The diner's camera pan and screen wipe. Players can't move until it's 0.
#define LOADING_TEXT VALUE(int, 0x79b364) // The debug menu's "Streaming display".
#define FREE_PLAY VALUE(int, 0x79b038)
#define RANDOM VALUE(uint32_t, 0x779bec)  // The state of the game's random numbers.
#define JEDI_BATTLE_PHASE VALUE(int16_t, 0x79aa94)

// The save.
#define STUDS VALUE(int, 0x32d8aa4)
#define TRUE_JEDI VALUE(uint8_t, 0x32d88a2)          // In how many chapters.
// 1 once the diner has started you between the Episode 2 and 3 doors, which it does the first time you return with
// Negotiations completed.
#define DOORS_SEEN VALUE(uint8_t, 0x32d88a3)
#define RECORD(CHAPTER) (0x32d89b0 + 8 * (CHAPTER))  // Open, completed, True Jedi, all minikits, how many minikits.
#define MINIKITS_FOUND(ROOM) VALUE(uint16_t, 0x32d88b0 + 2 * (ROOM))

// The status screen.
#define STATUS_READY VALUE(uint8_t, 0x79cdb8)        // 2, or 0 if there is no screen to show.
#define STATUS_CHAPTER VALUE(uint8_t, 0x79cdbd)
#define STATUS_NEXT VALUE(int8_t, 0x79cdbe)          // The next chapter, or -1.
#define STATUS_CHARACTER(PLAYER) VALUE(int16_t, 0x79cdc4 + 2 * (PLAYER))
#define STATUS_STUDS(PLAYER) VALUE(int, 0x79cdd0 + 4 * (PLAYER))
#define STATUS_STEPS ((const int8_t *)0x79cde8)
#define STATUS_MINIKIT_BONUS VALUE(uint8_t, 0x79ce0b)
#define STATUS_LEVEL_STUDS VALUE(float, 0x79ce0c)    // What both players collected.
#define STATUS_FIRST_TIME VALUE(uint8_t, 0x79ce20)   // Set if the chapter hadn't been completed before.
#define STATUS_NEW_CHARACTERS ((const uint8_t *)0x79cac0)
#define CREDITS(I) VALUE(int, 0x79b2d0 + 4 * (I))
#define CHAPTER_FLAGS(CHAPTER) VALUE(uint8_t, 0x7718fa + 0x68 * (CHAPTER)) // 4 marks an episode's ending.

enum {
    PODRACE_ARRIVAL = 0x17,
    PODRACE_B = 0x1b,
    PODRACE_OUTRO = 0x1f,
    PODRACE_STATUS = 0x20,
    GUNSHIP_A = 0x4c,
    GUNSHIP_B = 0x4d,
    GUNSHIP_STATUS = 0x4e,
    DOGFIGHT_A = 0x56,
    DOGFIGHT_STATUS = 0x57,
    DINER = 0x7b,
    TITLE = 0x7c,
};
enum { PODRACE = 3, MAUL = 5, GUNSHIP = 10, DOGFIGHT = 13, CHAPTERS = 19, BONUS = 20 };

static int to_counter; // The next time the diner loads, start in front of the doors.

static int among(int value, const uint8_t *list, unsigned count)
{
    for (unsigned i = 0; i < count; i++)
        if (list[i] == value)
            return 1;
    return 0;
}

// --- Cutscenes --------------------------------------------------------------------------------------------

// The game asks this about the scene that holds it up, each frame. If it has finished, the game does what the
// scene ends with, such as loading a room. Scenes that play while you do (the rocks in Podrace, the conveyor in
// Droid Factory) never get here.
static int __cdecl cutscene_finished(uint8_t *scene)
{
    if (!(VALUE(uint32_t, scene + 0x84) & 0x1000)) {
        GAME(void, 0x4b0700, (void *))(scene); // To its end.
        // Set while a scene waits for its music, and otherwise left to block the pause menu.
        VALUE(int, 0x32dca94) = 0;
        VALUE(int, 0x78d034) = 0;
    }
    return GAME(int, 0x4ad070, (void *))(scene);
}

// --- Progress ---------------------------------------------------------------------------------------------

static void count_true_jedi(void)
{
    int count = 0;
    for (int i = 0; i < CHAPTERS; i++)
        count += VALUE(uint8_t, RECORD(i) + 2) == 1;
    TRUE_JEDI = count;
}

#ifdef NOSHIPS
// Completes a ship level and gives the studs for it, the first time.
static void complete_ship_level(int chapter)
{
    if (VALUE(uint32_t, RECORD(chapter)) == 0x01010101)
        return;
    VALUE(uint32_t, RECORD(chapter)) = 0x01010101;
    VALUE(uint8_t, RECORD(chapter) + 4) = 10;
    VALUE(uint8_t, RECORD(chapter + 1)) = 1; // The next chapter is open.
    // Which minikits, as a save that has them all says it. Podrace's stay 0 there.
    if (chapter == GUNSHIP)
        MINIKITS_FOUND(GUNSHIP_A) = MINIKITS_FOUND(GUNSHIP_B) = 0x1f;
    else if (chapter == DOGFIGHT)
        MINIKITS_FOUND(DOGFIGHT_A) = 0x3ff;
    STUDS += chapter == PODRACE ? 75000 : 70000; // True Jedi and the 50,000 for the minikits.
    count_true_jedi();
}
#endif

// --- From one room to the next ----------------------------------------------------------------------------

// Runs a chapter's status screen at once: its progress, its rewards, and Continue Story.
// Returns 0 if the game has no screen to show.
static int run_status(int chapter)
{
    GAME(void, 0x48f660, (int, int))(chapter, 0);
    if (STATUS_READY != 2)
        return 0;
    for (const int8_t *step = STATUS_STEPS; *step != 10 && *step != -1; step++) {
        if (*step == 3) { // The players' studs.
            STUDS += STATUS_STUDS(0) + STATUS_STUDS(1);
            STATUS_STUDS(0) = STATUS_STUDS(1) = 0;
        } else if (*step == 4) { // All the minikits.
            if (STATUS_MINIKIT_BONUS)
                STUDS += 50000;
        } else if (*step == 5) { // New characters.
            for (int i = 0; i < 8 && STATUS_NEW_CHARACTERS[i] != 0xff; i++)
                GAME(int, 0x418270, (int))(STATUS_NEW_CHARACTERS[i]);
        }
    }
    int next = STATUS_NEXT;
    GAME(void, 0x492f00, (int))(0);
    // The game goes to an episode's ending next, which has only scenes. Stop at the diner, as status_exit() does.
    if (next != -1 && CHAPTER_FLAGS(next) & 4)
        TARGET = DINER;
    return 1;
}

// Goes past status screens, the outros before them and skipped ship levels, until there is a room to play.
static void skip_to_next_chapter(void)
{
    // Every status screen but the bonus level's.
    static const uint8_t statuses[] = {0x06, 0x0d, 0x16, 0x20, 0x2b, 0x32, 0x3d, 0x47, 0x4b,
                                       0x4e, 0x53, 0x57, 0x61, 0x63, 0x68, 0x6e, 0x73};
    static const uint8_t outros[] = {0x05, 0x0c, 0x15, 0x1e, 0x1f, 0x2a, 0x3b, 0x3c, 0x4a, 0x52, 0x5f, 0x60};
    for (;;) {
        int chapter = CHAPTER;
#ifdef NOSHIPS
        if (TARGET == PODRACE_ARRIVAL)
            complete_ship_level(chapter = PODRACE);
        else if (TARGET == GUNSHIP_A)
            complete_ship_level(chapter = GUNSHIP);
        else if (TARGET == DOGFIGHT_A)
            complete_ship_level(chapter = DOGFIGHT);
        else
#endif
        if (!among(TARGET, statuses, sizeof(statuses)) && !among(TARGET, outros, sizeof(outros)))
            return;
        // The diner has no record to write.
        if (chapter < 0 || chapter >= CHAPTERS || !run_status(chapter))
            return;
        // It still names the screen that was skipped, and a room without its own would go back there.
        NEXT = -1;
        if (TARGET == DINER) {
            // The game gives Player 1 their character before Player 2 and refuses one that is taken. After Vader,
            // Player 2 can still have the Obi-Wan that Player 1 asks for. Ask again now that they have moved.
            GAME(void, 0x4186b0, (int, int, int))(1, STATUS_CHARACTER(0), STATUS_CHARACTER(1));
            to_counter = 1;
            return;
        }
    }
}

static int skips_status(void)
{
    static int skips = -1;
    if (skips < 0)
        skips = GetEnvironmentVariableA(SKIP_STATUS, NULL, 0) != 0;
    return skips;
}

// The level switch, just before it reads which room to load.
static void __cdecl before_switch(void *level)
{
    // Loaded, played instead: the opening crawl and the intros.
    static const uint8_t intros[][2] = {
        {0x00, 0x02}, {0x07, 0x08}, {0x0e, 0x11}, {0x21, 0x24}, {0x2c, 0x2d}, {0x34, 0x36}, {0x3e, 0x41},
        {0x48, 0x49}, {0x4f, 0x50}, {0x69, 0x6b}, {0x6f, 0x70}, {0x77, 0x78},
#ifdef NOSHIPS // If skip_to_next_chapter() didn't go past them. Their last room ends at once.
        {PODRACE_ARRIVAL, PODRACE_OUTRO}, {GUNSHIP_A, GUNSHIP_B},
#else
        {PODRACE_ARRIVAL, PODRACE_B},
#endif
    };
    GAME(void, 0x450c40, (void *))(level);
    // Set by now, whether a chapter was picked in the diner or the last one led here. Don't send an outro to its
    // status screen here instead: the game has already loaded the outro behind the last room, and shows that.
    if (!FREE_PLAY && skips_status())
        skip_to_next_chapter();
    for (unsigned i = 0; i < sizeof(intros) / sizeof(*intros); i++)
        if (TARGET == intros[i][0]) {
            TARGET = intros[i][1];
            break;
        }
    // Without a chapter to come from, the diner starts as it does for a loaded save: not at that chapter's door.
    if (TARGET == DINER && to_counter) {
        // After Episode 1 always start between those doors, even if an earlier return already did.
        if (CHAPTER == MAUL && !FREE_PLAY)
            DOORS_SEEN = 0;
        CHAPTER = -1;
    }
    to_counter = 0;
}

// Leaving a status screen that did show. The endings and the credits, which the game loads next, only have scenes.
static void __cdecl status_exit(int to_diner)
{
    int bonus = STATUS_CHAPTER == BONUS, next = STATUS_NEXT;
    int credits[2] = {CREDITS(0), CREDITS(1)};
    GAME(void, 0x492f00, (int))(to_diner);
    if (bonus) {
        TARGET = DINER;
        CREDITS(0) = credits[0];
        CREDITS(1) = credits[1];
        to_counter = 1;
    } else if (!to_diner && next != -1 && CHAPTER_FLAGS(next) & 4) {
        TARGET = DINER;
        to_counter = 1;
    }
}

// --- Player 2 ---------------------------------------------------------------------------------------------

// The camera drops a player who is out of its view. While a room is about to load it can be anywhere, and the
// status screen would then save that Player 2 had left.
static void __cdecl drop_player(int player, int how)
{
    if (TARGET == -1)
        GAME(void, 0x42db40, (int, int))(player, how);
}

// --- Jedi Battle ------------------------------------------------------------------------------------------

// In phases 4 and 5 the arena picks which droids play, from random numbers that all of the game shares. The first
// is coolestto's "BEST" seed, the second is what the game has in phase 5 after it.
static void __cdecl seed_jedi_battle(void)
{
    if (JEDI_BATTLE_PHASE == 4)
        RANDOM = 0x0bd22dc6;
    else if (JEDI_BATTLE_PHASE == 5)
        RANDOM = 0x4a71d3aa;
}

// Takes the place of `mov ebx, 0x79ab54`, just before the pick.
__attribute__((naked)) static void jedi_battle_pick(void)
{
    __asm__("pushfl\n pushal\n call %P0\n popal\n popfl\n movl $0x79ab54, %%ebx\n ret" : : "i"(seed_jedi_battle));
}

// --- Each frame -------------------------------------------------------------------------------------------

static int held(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

// F9 or Shift + Backspace. Does what the game's own Quit does.
static void title_keys(void)
{
    static int was;
    int now = held(VK_F9) || (held(VK_SHIFT) && held(VK_BACK));
    if (now) {
        DWORD process = 0;
        GetWindowThreadProcessId(GetForegroundWindow(), &process);
        now = process == GetCurrentProcessId();
    }
    if (now && !was && AREA != TITLE && TARGET != TITLE) {
        VALUE(uint8_t, 0x79b0e0) = 0;
        VALUE(int, 0x79b140) = 0;
        VALUE(int, 0x7721bc) = -1;
        TARGET = TITLE;
        VALUE(int, 0x79bd78) = 1;
    }
    was = now;
}

static void __cdecl each_frame(int *flag)
{
    // Rooms that only lead to a status screen, and the screens themselves.
    static const uint8_t endings[] = {0x06, 0x0d, 0x16, 0x2b, 0x3c, 0x3d, 0x4b, 0x60, 0x61,
#ifdef NOSHIPS
                                      PODRACE_STATUS, GUNSHIP_STATUS,
#endif
    };
    WIPE = 0;
    if (!FREE_PLAY && among(NEXT, endings, sizeof(endings)))
        TARGET = NEXT;

#ifdef NOSHIPS
    // If skip_to_next_chapter() left a ship level to load, it ends at once.
    if (AREA == DOGFIGHT_A)
        TARGET = DOGFIGHT_STATUS;
    if (TARGET == PODRACE_STATUS)
        complete_ship_level(PODRACE);
    else if (TARGET == GUNSHIP_STATUS)
        complete_ship_level(GUNSHIP);
    else if (TARGET == DOGFIGHT_STATUS)
        complete_ship_level(DOGFIGHT);
#endif

    // The game doesn't let you skip through the first status screen of a new game, the one of Negotiations. With no
    // studs to count, you can.
    if (STATUS_CHAPTER != 0 || STATUS_LEVEL_STUDS == 0)
        STATUS_FIRST_TIME = 0;

    // The game's own "Loading" text, in the rooms that load the next one as you walk.
    LOADING_TEXT = AREA == 0x04 || AREA == 0x0a || AREA == 0x2f || AREA == 0x5c || AREA == 0x6c ||
                   (AREA == 0x59 && NEXT != 0x5c) || (PREVIOUS == 0x59 && NEXT != 0x58);

    if (AREA == DINER)
        count_true_jedi();
    title_keys();
    GAME(void, 0x4572f0, (int *))(flag);
}

// --- Putting it in the game -------------------------------------------------------------------------------

typedef struct {
    uintptr_t address;
    uint8_t stock[8], bytes[8]; // `bytes` where there is no hook.
    unsigned size;
    const void *hook;           // For a call: where it goes instead.
} Change;

#define CALL(ADDRESS, TARGET, HOOK)                                                                          \
    {ADDRESS, {0xe8, (uint8_t)((TARGET) - (ADDRESS) - 5), (uint8_t)(((TARGET) - (ADDRESS) - 5) >> 8),          \
               (uint8_t)(((TARGET) - (ADDRESS) - 5) >> 16), (uint8_t)(((TARGET) - (ADDRESS) - 5) >> 24)},      \
     {0}, 5, HOOK}

static const Change changes[] = {
    CALL(0x41d35c, 0x4ad070, cutscene_finished),
    CALL(0x458d5b, 0x450c40, before_switch),
    CALL(0x458929, 0x4572f0, each_frame),
    CALL(0x494042, 0x492f00, status_exit),
    CALL(0x4940cd, 0x492f00, status_exit),
    CALL(0x494115, 0x492f00, status_exit),
    CALL(0x4317c4, 0x42db40, drop_player),
    {0x44c0b2, {0xbb, 0x54, 0xab, 0x79, 0x00}, {0}, 5, jedi_battle_pick},
    // Status screens that still show go by as if Jump was held, if each_frame() cleared STATUS_FIRST_TIME.
    {0x49317a, {0x74, 0x08}, {0x74, 0x34}, 2, NULL},
    // The save menu after one opens at once: a wait of 0 seconds, not 1.
    {0x493fad, {0x00, 0x00, 0x80, 0x3f}, {0x00, 0x00, 0x00, 0x00}, 4, NULL},
    // A new game starts in the diner without the camera pan.
    {0x45ce86, {0x01, 0x00, 0x00, 0x00}, {0x00, 0x00, 0x00, 0x00}, 4, NULL},
};
enum { CHANGES = sizeof(changes) / sizeof(*changes) };

static int stock(void)
{
    for (unsigned i = 0; i < CHANGES; i++) {
        uint8_t now[8];
        SIZE_T got;
        if (!ReadProcessMemory(GetCurrentProcess(), (void *)changes[i].address, now, changes[i].size, &got) ||
            memcmp(now, changes[i].stock, changes[i].size))
            return 0;
    }
    return 1;
}

static void put(const Change *change)
{
    uint8_t bytes[8];
    DWORD protection;
    memcpy(bytes, change->bytes, sizeof(bytes));
    if (change->hook) {
        uint32_t distance = (uint32_t)change->hook - (change->address + 5);
        bytes[0] = 0xe8;
        memcpy(bytes + 1, &distance, 4);
    }
    // All of it in one write, so that the game can't run half of it.
    LONG64 *at = (LONG64 *)change->address, before, after;
    if (!VirtualProtect(at, 8, PAGE_EXECUTE_READWRITE, &protection))
        return;
    do {
        memcpy(&before, at, 8);
        after = before;
        memcpy(&after, bytes, change->size);
    } while (InterlockedCompareExchange64(at, after, before) != before);
    VirtualProtect(at, 8, protection, &protection);
    FlushInstructionCache(GetCurrentProcess(), at, 8);
}

// The game's code is encrypted until SecuROM has run, which takes a few seconds. All of the changes or none: with
// another version of the game this waits for bytes that never come.
static DWORD WINAPI install(void *unused)
{
    (void)unused;
    do {
        while (!stock())
            Sleep(100);
        Sleep(500); // Let it settle.
    } while (!stock());
    for (unsigned i = 0; i < CHANGES; i++)
        put(&changes[i]);
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE dll, DWORD reason, void *unused)
{
    (void)unused;
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(dll);
        HANDLE thread = CreateThread(NULL, 0, install, NULL, 0, NULL);
        if (thread)
            CloseHandle(thread);
    }
    return TRUE;
}
#endif
