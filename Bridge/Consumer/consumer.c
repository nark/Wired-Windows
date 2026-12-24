/*
 * The smallest program that uses the bridge: in C, with nothing of Swift in it, as C# does.
 * usage: consumer <data folder> <wired.xml> <host> <port>
 * Connects, joins the main chat, says a line, waits to hear it, and closes. Exit code 0 when all went well.
 */
#include "wired_bridge.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
#define pause_ms(ms) Sleep(ms)
#else
#include <unistd.h>
#define pause_ms(ms) usleep((ms) * 1000)
#endif

typedef struct { volatile int joined, heard, stopped, calls; } progress;

static void WIRED_CALL on_event(void *context, uint64_t session, const char *event, const uint8_t *json, size_t length) {
    progress *seen = context;
    char *text = malloc(length + 1); /* not ended by a zero, and gone when this returns */
    if (!text) return;
    memcpy(text, json, length);
    text[length] = 0;
    seen->calls++;
    printf("%llu %s %.120s\n", (unsigned long long)session, event, strcmp(event, "server") && strcmp(event, "icon") ? text : "...");
    if (!strcmp(event, "chat.people")) seen->joined = 1;
    if (!strcmp(event, "chat.message") && strstr(text, "hello from C")) seen->heard = 1;
    if (!strcmp(event, "connection") && strstr(text, "\"stopped\"")) seen->stopped = 1;
    free(text);
}

static int wait_for(volatile int *flag, const volatile int *stopped) {
    for (int i = 0; i < 1500 && !*flag && !*stopped; i++) pause_ms(10);
    return *flag;
}

int main(int argc, char **argv) {
    if (argc != 5) return 2;
    setvbuf(stdout, NULL, _IONBF, 0);
    if (wired_bridge_version() >> 16 != WIRED_BRIDGE_VERSION_MAJOR) return 3;

    progress seen = {0};
    wired_engine_options options = {0};
    options.size = sizeof options;
    options.version_major = WIRED_BRIDGE_VERSION_MAJOR;
    options.data_folder = argv[1];
    options.specification = argv[2];
    options.application_name = "Consumer";
    options.application_version = "1.0";
    options.application_build = "1";
    uint64_t engine = 0, session = 0, request = 0;
    if (wired_engine_open(&options, on_event, &seen, &engine) != WIRED_OK) return 4;

    char configuration[512];
    int length = snprintf(configuration, sizeof configuration,
                          "{\"host\":\"%s\",\"port\":%d,\"login\":\"guest\",\"nick\":\"C\",\"status\":\"\",\"reconnect\":false}", argv[3], atoi(argv[4]));
    if (wired_session_open(engine, (const uint8_t *)configuration, (size_t)length, NULL, 0, &session) != WIRED_OK) return 5;
    if (!wait_for(&seen.joined, &seen.stopped)) return 6;
    const char *say = "{\"chat\":1,\"text\":\"hello from C\"}";
    if (wired_session_send(session, "chat.say", (const uint8_t *)say, strlen(say), &request) != WIRED_OK || !request) return 7;
    if (!wait_for(&seen.heard, &seen.stopped)) return 8;

    if (wired_session_close(session) != WIRED_OK || wired_session_close(session) != WIRED_INVALID_HANDLE) return 9;
    if (wired_engine_close(engine) != WIRED_OK || wired_engine_close(engine) != WIRED_INVALID_HANDLE) return 10;
    int calls = seen.calls;
    pause_ms(300);
    if (seen.calls != calls) return 11;
    uint32_t engines = 9, sessions = 9, connections = 9;
    for (int i = 0; i < 500; i++) {
        wired_bridge_counts(&engines, &sessions, &connections);
        if (!engines && !sessions && !connections) break;
        pause_ms(10);
    }
    printf("done: %d events, %u engines, %u sessions, %u connections left\n", calls, engines, sessions, connections);
    return engines || sessions || connections ? 12 : 0;
}
