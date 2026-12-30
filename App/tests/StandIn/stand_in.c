/*
 * A WiredBridge.dll without Swift: it repeats what it receives, so that the tests see what crossed
 * the interface, on Windows and with the calling conventions of Windows. Not the bridge, nor a demo.
 */
#include "wired_bridge.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <windows.h>

#ifdef _MSC_VER
/* The header does not say "exported", and this compiler wants both to agree: the linker is told. */
#pragma comment(linker, "/EXPORT:wired_bridge_version /EXPORT:wired_engine_open /EXPORT:wired_engine_close /EXPORT:wired_session_open /EXPORT:wired_session_close /EXPORT:wired_session_send /EXPORT:wired_ask /EXPORT:wired_bridge_counts")
#define EXPORT
#else
#define EXPORT __declspec(dllexport)
#endif

typedef struct entry { uint64_t session; char event[40]; char *json; struct entry *next; } entry;

static CRITICAL_SECTION gate;
static CONDITION_VARIABLE changed;
static INIT_ONCE once = INIT_ONCE_STATIC_INIT;
static entry *first, *last;
static HANDLE thread;
static DWORD thread_id;
static uint64_t engine, number;
static uint64_t sessions[16];
static int is_closing;
static wired_event_callback callback;
static void *callback_context;
static char opened[8192];

static BOOL CALLBACK prepare(PINIT_ONCE o, PVOID p, PVOID *c) { (void)o; (void)p; (void)c; InitializeCriticalSection(&gate); InitializeConditionVariable(&changed); return TRUE; }

static void hex(char *out, size_t room, const void *bytes, size_t length) {
    size_t at = strlen(out);
    for (size_t i = 0; i < length && at + 3 < room; i++, at += 2) sprintf(out + at, "%02x", ((const uint8_t *)bytes)[i]);
}

static void tell(uint64_t session, const char *event, const char *json) {
    entry *made = calloc(1, sizeof *made);
    made->session = session;
    strncpy(made->event, event, sizeof made->event - 1);
    made->json = _strdup(json);
    EnterCriticalSection(&gate);
    if (last) last->next = made; else first = made;
    last = made;
    WakeAllConditionVariable(&changed);
    LeaveCriticalSection(&gate);
}

static DWORD WINAPI deliver(LPVOID unused) {
    (void)unused;
    for (;;) {
        EnterCriticalSection(&gate);
        while (!first && !is_closing) SleepConditionVariableCS(&changed, &gate, INFINITE);
        entry *next = is_closing ? NULL : first;
        if (next) { first = next->next; if (!first) last = NULL; }
        LeaveCriticalSection(&gate);
        if (!next) return 0;
        size_t length = strlen(next->json);
        /* Neither ended by a zero nor there afterwards: what the header says. */
        uint8_t *copy = malloc(length + 1);
        memcpy(copy, next->json, length);
        copy[length] = 0xFF;
        callback(callback_context, next->session, next->event, copy, length);
        memset(copy, 0xFF, length + 1);
        free(copy);
        free(next->json);
        free(next);
    }
}

EXPORT uint32_t WIRED_CALL wired_bridge_version(void) { return WIRED_BRIDGE_VERSION_MAJOR << 16 | WIRED_BRIDGE_VERSION_MINOR; }

EXPORT int32_t WIRED_CALL wired_engine_open(const wired_engine_options *options, wired_event_callback call, void *context, uint64_t *out) {
    InitOnceExecuteOnce(&once, prepare, NULL, NULL);
    if (options->size != sizeof *options) return WIRED_INCOMPATIBLE_VERSION;
    if (options->version_major != WIRED_BRIDGE_VERSION_MAJOR) return WIRED_INCOMPATIBLE_VERSION;
    if (!strcmp(options->specification, "missing")) return WIRED_NO_SPECIFICATION;
    const char *texts[] = {options->data_folder, options->specification, options->application_name, options->application_version, options->application_build};
    const char *names[] = {"nick", "status", "login", "address", "host"};
    strcpy(opened, "{\"user\":1");
    for (int i = 0; i < 5; i++) { sprintf(opened + strlen(opened), ",\"%s\":\"", names[i]); hex(opened, sizeof opened, texts[i], strlen(texts[i])); strcat(opened, "\""); }
    strcat(opened, ",\"application\":\"");
    hex(opened, sizeof opened, options->storage_key, options->storage_key_length);
    strcat(opened, "\"");
    callback = call;
    callback_context = context;
    is_closing = 0;
    *out = engine = ++number;
    thread = CreateThread(NULL, 0, deliver, NULL, 0, &thread_id);
    return WIRED_OK;
}

EXPORT int32_t WIRED_CALL wired_engine_close(uint64_t given) {
    if (!given || given != engine) return WIRED_INVALID_HANDLE;
    if (GetCurrentThreadId() == thread_id) return WIRED_IN_CALLBACK;
    EnterCriticalSection(&gate);
    is_closing = 1;
    WakeAllConditionVariable(&changed);
    LeaveCriticalSection(&gate);
    WaitForSingleObject(thread, INFINITE);
    CloseHandle(thread);
    engine = 0;
    first = last = NULL;
    memset(sessions, 0, sizeof sessions);
    return WIRED_OK;
}

EXPORT int32_t WIRED_CALL wired_session_open(uint64_t given, const uint8_t *configuration, size_t configuration_length,
                                             const uint8_t *password, size_t password_length, uint64_t *out) {
    *out = 0;
    if (given != engine) return WIRED_INVALID_HANDLE;
    if (password_length > 100) return WIRED_INVALID_ARGUMENT;
    for (int i = 0; i < 16; i++) if (!sessions[i]) {
        *out = sessions[i] = ++number;
        char *json = calloc(1, 65536);
        strcpy(json, opened);
        strcat(json, ",\"system\":\"");
        hex(json, 65000, password, password_length);
        strcat(json, "\",\"cipher\":\"");
        hex(json, 65000, configuration, configuration_length);
        strcat(json, "\"}");
        tell(*out, "person.details", json);
        free(json);
        return WIRED_OK;
    }
    return WIRED_BUSY;
}

static int slot(uint64_t session) { for (int i = 0; i < 16; i++) if (session && sessions[i] == session) return i; return -1; }

EXPORT int32_t WIRED_CALL wired_session_close(uint64_t session) {
    int at = slot(session);
    if (at < 0) return WIRED_INVALID_HANDLE;
    sessions[at] = 0;
    return WIRED_OK;
}

EXPORT int32_t WIRED_CALL wired_session_send(uint64_t session, const char *command, const uint8_t *json, size_t json_length, uint64_t *request) {
    *request = 0;
    if (slot(session) < 0) return WIRED_INVALID_HANDLE;
    *request = ++number;
    char *text = calloc(1, 65536);
    sprintf(text, "{\"conversation\":\"%s\",\"message\":\"", command);
    hex(text, 65000, json, json_length);
    strcat(text, "\",\"nick\":\"\",\"text\":\"\",\"own\":false,\"time\":0,\"offline\":false,\"encrypted\":false,\"readable\":true,\"attachments\":[]}");
    tell(session, "conversation.message", text);
    /* What a newer bridge may send, then what none should. */
    tell(session, "from.the.future", "{\"a\":1}");
    tell(session, "chat.topicChanged", "{\"chat\":\"not a number\"}");
    tell(session, "chat.topicChanged", "");
    sprintf(text, "{\"request\":%llu}", (unsigned long long)*request);
    tell(session, "request.done", text);
    free(text);
    return WIRED_OK;
}

/* Repeats as well: the place is the number of bytes that came, and the first of them. */
EXPORT int32_t WIRED_CALL wired_ask(const char *question, const uint8_t *json, size_t json_length, wired_answer_callback answer, void *context) {
    char text[200];
    if (!strcmp(question, "mentions.find")) sprintf(text, "{\"places\":[{\"start\":%u,\"length\":%u}]}", (unsigned)json_length, (unsigned)json[0]);
    else if (!strcmp(question, "invitation.read")) sprintf(text, "{\"name\":\"%s\",\"address\":\"%u\"}", question, (unsigned)json_length);
    else sprintf(text, "{\"nicks\":[\"%s\"],\"start\":%u,\"length\":0}", question, (unsigned)json_length);
    size_t length = strlen(text);
    text[length] = (char)0xFF;
    answer(context, (const uint8_t *)text, length);
    return WIRED_OK;
}

EXPORT void WIRED_CALL wired_bridge_counts(uint32_t *engines, uint32_t *open, uint32_t *connections) {
    *engines = engine ? 1 : 0;
    *open = 0;
    for (int i = 0; i < 16; i++) *open += sessions[i] != 0;
    *connections = 0;
}
