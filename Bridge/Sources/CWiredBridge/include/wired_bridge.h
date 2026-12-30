/*
 * The Wired library for programs that are not written in Swift.
 *
 * HANDLES. Engines and sessions are numbers, never pointers. A number is never given twice: using
 * one that is closed, or that never existed, returns WIRED_INVALID_HANDLE and does nothing.
 *
 * MEMORY. What you pass is copied before the function returns: free it when you like. What the
 * callbacks receive belongs to the bridge and is only valid until they return: copy it.
 * The bridge never gives memory to free.
 *
 * TEXT is UTF-8. Lengths are in bytes. The JSON of commands, events and questions is described in
 * Contract/contract.json.
 *
 * THREADS. One rule: every function may be called from any thread, and none waits for the network;
 * the callback is called on a thread of the bridge, one event at a time and in order. So:
 *   - the callback must return quickly, and must never wait for a thread that calls the bridge;
 *   - from the callback, every function may be called except wired_engine_close;
 *   - while the callback runs, nothing else is delivered, and the servers are asked to wait: a slow
 *     program does not fill the memory.
 *
 * ERRORS are returned, or arrive as events. Nothing stops the program.
 *
 * The library must not be unloaded once an engine was opened.
 */
#ifndef WIRED_BRIDGE_H
#define WIRED_BRIDGE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define WIRED_BRIDGE_VERSION_MAJOR 2
#define WIRED_BRIDGE_VERSION_MINOR 14

#if defined(_WIN32)
#define WIRED_CALL __cdecl
#else
#define WIRED_CALL
#endif

/* Results of the functions. */
#define WIRED_OK 0
#define WIRED_INVALID_HANDLE 1
#define WIRED_INVALID_ARGUMENT 2
/* The JSON is not that of the contract. */
#define WIRED_INVALID_JSON 3
#define WIRED_UNKNOWN_COMMAND 4
/* wired_engine_close was called from the callback. */
#define WIRED_IN_CALLBACK 5
/* The program was written for another major version of this file. */
#define WIRED_INCOMPATIBLE_VERSION 6
/* wired.xml, the description of the protocol, is missing or damaged. */
#define WIRED_NO_SPECIFICATION 7
/* Too much is already waiting: try again later. */
#define WIRED_BUSY 8

/* `json` holds `json_length` bytes and is not followed by a zero. `event` is a name of the contract. */
typedef void (WIRED_CALL *wired_event_callback)(void *context, uint64_t session, const char *event,
                                                const uint8_t *json, size_t json_length);

typedef struct wired_engine_options {
    /* sizeof(wired_engine_options): later versions may add fields at the end. */
    uint32_t size;
    /* WIRED_BRIDGE_VERSION_MAJOR */
    uint32_t version_major;
    /* The folder where the bridge keeps the identities of the servers and the sealed keys. */
    const char *data_folder;
    /* The path of wired.xml, or NULL to look beside the program. */
    const char *specification;
    /* What the servers are told of the program. */
    const char *application_name;
    const char *application_version;
    const char *application_build;
    /* 32 random bytes the program keeps secret and gives at each start: they seal the private keys of
       the messages left while the user is away. NULL: those messages can be neither received nor sent. */
    const uint8_t *storage_key;
    size_t storage_key_length;
} wired_engine_options;

/* (major << 16) | minor */
uint32_t WIRED_CALL wired_bridge_version(void);

int32_t WIRED_CALL wired_engine_open(const wired_engine_options *options, wired_event_callback callback,
                                     void *context, uint64_t *engine);

/* Closes the engine and its sessions. Waits for the callback under way, if any: once this returns,
   the callback is not called again and `context` can be freed. */
int32_t WIRED_CALL wired_engine_close(uint64_t engine);

/* Opens a session and starts connecting. `configuration` is a SessionConfiguration. The password may
   be NULL with a length of 0; it is kept in memory only, for the reconnections and the transfers. */
int32_t WIRED_CALL wired_session_open(uint64_t engine, const uint8_t *configuration, size_t configuration_length,
                                      const uint8_t *password, size_t password_length, uint64_t *session);

/* No event of the session starts after this returns. One already started on another thread ends. */
int32_t WIRED_CALL wired_session_close(uint64_t session);

/* Asks something of a session. The outcome arrives as request.done or request.failed, with the number
   written in `request` (which may be NULL). */
int32_t WIRED_CALL wired_session_send(uint64_t session, const char *command, const uint8_t *json,
                                      size_t json_length, uint64_t *request);

/* `json` holds `json_length` bytes, is not followed by a zero, and is only valid until this returns. */
typedef void (WIRED_CALL *wired_answer_callback)(void *context, const uint8_t *json, size_t json_length);

/* Asks a question of the contract that needs neither an engine nor a server. `answer` is called once,
   on this thread, before this returns; not at all when the result is not WIRED_OK. */
int32_t WIRED_CALL wired_ask(const char *question, const uint8_t *json, size_t json_length,
                             wired_answer_callback answer, void *context);

/* How many engines, sessions and network connections are alive, for the tests that look for leaks. */
void WIRED_CALL wired_bridge_counts(uint32_t *engines, uint32_t *sessions, uint32_t *connections);

#ifdef __cplusplus
}
#endif
#endif
