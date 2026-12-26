/*
 * wired_bridge.h for programs in Java or Kotlin. No rule of its own: each function calls the one of
 * the same purpose, and the texts cross as UTF-8 bytes, since those of JNI are not quite UTF-8.
 *
 * The other side is the class fr.readwrite.wired.bridge.NativeBridge, which declares:
 *   static native int version();
 *   static native long openEngine(NativeBridge self, byte[] folder, byte[] specification, byte[] name,
 *                                 byte[] version, byte[] build, byte[] storageKey, int[] status);
 *   static native int closeEngine(long engine);
 *   static native long openSession(long engine, byte[] configuration, byte[] password, int[] status);
 *   static native int closeSession(long session);
 *   static native long send(long session, byte[] command, byte[] json, int[] status);
 *   static native void counts(int[] three);
 *   static native byte[] ask(byte[] question, byte[] json, int[] status);   since 2.11; may be left out
 *   void onEvent(long session, byte[] event, byte[] json);   called on a thread of the library
 */
#include "wired_bridge.h"
#include "wired_jni.h"

#include <jni.h>
#include <pthread.h>
#include <stdlib.h>
#include <string.h>

static JavaVM *machine;
static jmethodID on_event_method;
static pthread_key_t attached;

/* ---- What an engine calls back ---- */

/* The object that receives the events of an engine, kept alive until the engine is closed. */
typedef struct listener {
    uint64_t engine;
    jobject object;
    struct listener *next;
} listener;

static listener *listeners;
static pthread_mutex_t listeners_lock = PTHREAD_MUTEX_INITIALIZER;

static void remember(listener *entry) {
    pthread_mutex_lock(&listeners_lock);
    entry->next = listeners;
    listeners = entry;
    pthread_mutex_unlock(&listeners_lock);
}

static listener *forget(uint64_t engine) {
    pthread_mutex_lock(&listeners_lock);
    listener **place = &listeners;
    while (*place && (*place)->engine != engine) place = &(*place)->next;
    listener *found = *place;
    if (found) *place = found->next;
    pthread_mutex_unlock(&listeners_lock);
    return found;
}

/* The threads of the library come and go: each one is known to Java from its first event to its end. */
static void detach(void *environment) {
    (void)environment;
    (*machine)->DetachCurrentThread(machine);
}

static JNIEnv *environment(void) {
    JNIEnv *env = NULL;
    if ((*machine)->GetEnv(machine, (void **)&env, JNI_VERSION_1_6) == JNI_OK) return env;
    JavaVMAttachArgs arguments = {JNI_VERSION_1_6, "Wired bridge", NULL};
#ifdef __ANDROID__
    if ((*machine)->AttachCurrentThreadAsDaemon(machine, &env, &arguments) != JNI_OK) return NULL;
#else
    if ((*machine)->AttachCurrentThreadAsDaemon(machine, (void **)&env, &arguments) != JNI_OK) return NULL;
#endif
    pthread_setspecific(attached, env);
    return env;
}

static jbyteArray java_bytes(JNIEnv *env, const void *bytes, size_t length) {
    if (length > INT32_MAX) return NULL;
    jbyteArray array = (*env)->NewByteArray(env, (jsize)length);
    if (array && length) (*env)->SetByteArrayRegion(env, array, 0, (jsize)length, bytes);
    return array;
}

static void on_event(void *context, uint64_t session, const char *event, const uint8_t *json, size_t length) {
    JNIEnv *env = environment();
    if (!env) return;
    listener *to = context;
    /* This thread may never return to Java: what is created here is let go here. */
    if ((*env)->PushLocalFrame(env, 4) != JNI_OK) { (*env)->ExceptionClear(env); return; }
    jbyteArray name = java_bytes(env, event, strlen(event));
    jbyteArray content = name ? java_bytes(env, json, length) : NULL;
    if (content) (*env)->CallVoidMethod(env, to->object, on_event_method, (jlong)session, name, content);
    /* Too little memory for one event, or a mistake of the program: the library goes on. */
    if ((*env)->ExceptionCheck(env)) (*env)->ExceptionClear(env);
    (*env)->PopLocalFrame(env, NULL);
}

/* ---- What Java gives ---- */

typedef struct { uint8_t *bytes; size_t length; int is_valid; } copied;

/* Followed by a zero, for the texts. NULL gives nothing, which is not an error. */
static copied copy(JNIEnv *env, jbyteArray array) {
    copied result = {NULL, 0, 1};
    if (!array) return result;
    jsize length = (*env)->GetArrayLength(env, array);
    result.bytes = calloc((size_t)length + 1, 1);
    if (!result.bytes) { result.is_valid = 0; return result; }
    (*env)->GetByteArrayRegion(env, array, 0, length, (jbyte *)result.bytes);
    result.length = (size_t)length;
    return result;
}

/* Erased first: it may have been a password or a key. */
static void release(copied content) {
    volatile uint8_t *byte = content.bytes;
    for (size_t i = 0; i < content.length; i++) byte[i] = 0;
    free(content.bytes);
}

/* A text that holds a zero would be read shorter than it is. */
static int is_text(copied content) { return content.is_valid && (!content.bytes || strlen((char *)content.bytes) == content.length); }

static void tell(JNIEnv *env, jintArray status, int32_t value) {
    jint number = value;
    if (status && (*env)->GetArrayLength(env, status) > 0) (*env)->SetIntArrayRegion(env, status, 0, 1, &number);
}

/* ---- The functions ---- */

static jint JNICALL jni_version(JNIEnv *env, jclass type) {
    (void)env; (void)type;
    return (jint)wired_bridge_version();
}

static jlong JNICALL jni_open_engine(JNIEnv *env, jclass type, jobject self, jbyteArray folder, jbyteArray specification,
                                     jbyteArray name, jbyteArray version, jbyteArray build, jbyteArray storage_key, jintArray status) {
    (void)type;
    copied given[6] = {copy(env, folder), copy(env, specification), copy(env, name), copy(env, version), copy(env, build), copy(env, storage_key)};
    uint64_t engine = 0;
    int32_t result = WIRED_INVALID_ARGUMENT;
    listener *to = calloc(1, sizeof *to);
    int is_valid = to && self && given[5].is_valid;
    for (int i = 0; i < 5; i++) is_valid = is_valid && is_text(given[i]);
    if (is_valid && (to->object = (*env)->NewGlobalRef(env, self))) {
        wired_engine_options options = {0};
        options.size = sizeof options;
        options.version_major = WIRED_BRIDGE_VERSION_MAJOR;
        options.data_folder = (const char *)given[0].bytes;
        options.specification = (const char *)given[1].bytes;
        options.application_name = (const char *)given[2].bytes;
        options.application_version = (const char *)given[3].bytes;
        options.application_build = (const char *)given[4].bytes;
        options.storage_key = given[5].length ? given[5].bytes : NULL;
        options.storage_key_length = given[5].length;
        result = wired_engine_open(&options, on_event, to, &engine);
    }
    if (result == WIRED_OK) {
        to->engine = engine;
        remember(to);
    } else if (to) {
        if (to->object) (*env)->DeleteGlobalRef(env, to->object);
        free(to);
    }
    for (int i = 0; i < 6; i++) release(given[i]);
    tell(env, status, result);
    return (jlong)engine;
}

static jint JNICALL jni_close_engine(JNIEnv *env, jclass type, jlong engine) {
    (void)type;
    int32_t result = wired_engine_close((uint64_t)engine);
    /* Only once the library promises not to call again. */
    listener *found = result == WIRED_OK ? forget((uint64_t)engine) : NULL;
    if (found) {
        (*env)->DeleteGlobalRef(env, found->object);
        free(found);
    }
    return result;
}

static jlong JNICALL jni_open_session(JNIEnv *env, jclass type, jlong engine, jbyteArray configuration, jbyteArray password, jintArray status) {
    (void)type;
    copied content = copy(env, configuration), secret = copy(env, password);
    uint64_t session = 0;
    int32_t result = WIRED_INVALID_ARGUMENT;
    if (content.is_valid && secret.is_valid) {
        result = wired_session_open((uint64_t)engine, content.bytes, content.length, secret.bytes, secret.length, &session);
    }
    release(content);
    release(secret);
    tell(env, status, result);
    return (jlong)session;
}

static jint JNICALL jni_close_session(JNIEnv *env, jclass type, jlong session) {
    (void)env; (void)type;
    return wired_session_close((uint64_t)session);
}

static jlong JNICALL jni_send(JNIEnv *env, jclass type, jlong session, jbyteArray command, jbyteArray json, jintArray status) {
    (void)type;
    copied name = copy(env, command), content = copy(env, json);
    uint64_t request = 0;
    int32_t result = WIRED_INVALID_ARGUMENT;
    if (is_text(name) && content.is_valid) {
        result = wired_session_send((uint64_t)session, (const char *)name.bytes, content.bytes, content.length, &request);
    }
    release(name);
    release(content); /* a command may hold a new password */
    tell(env, status, result);
    return (jlong)request;
}

typedef struct { JNIEnv *env; jbyteArray array; } answered;

/* On the thread that asks. */
static void on_answer(void *context, const uint8_t *json, size_t length) {
    answered *to = context;
    to->array = java_bytes(to->env, json, length);
}

static jbyteArray JNICALL jni_ask(JNIEnv *env, jclass type, jbyteArray question, jbyteArray json, jintArray status) {
    (void)type;
    copied name = copy(env, question), content = copy(env, json);
    answered to = {env, NULL};
    int32_t result = WIRED_INVALID_ARGUMENT;
    if (is_text(name) && content.is_valid) result = wired_ask((const char *)name.bytes, content.bytes, content.length, on_answer, &to);
    release(name);
    release(content);
    if (!(*env)->ExceptionCheck(env)) tell(env, status, result);
    return to.array;
}

static void JNICALL jni_counts(JNIEnv *env, jclass type, jintArray three) {
    (void)type;
    uint32_t engines = 0, sessions = 0, connections = 0;
    wired_bridge_counts(&engines, &sessions, &connections);
    jint values[3] = {(jint)engines, (jint)sessions, (jint)connections};
    if (three && (*env)->GetArrayLength(env, three) >= 3) (*env)->SetIntArrayRegion(env, three, 0, 3, values);
}

JNIEXPORT jint JNICALL JNI_OnLoad(JavaVM *vm, void *reserved) {
    (void)reserved;
    machine = vm;
    JNIEnv *env = NULL;
    if ((*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6) != JNI_OK) return JNI_ERR;
    if (pthread_key_create(&attached, detach) != 0) return JNI_ERR;
#define SELF "fr/readwrite/wired/bridge/NativeBridge"
    jclass type = (*env)->FindClass(env, SELF);
    if (!type) return JNI_ERR;
    on_event_method = (*env)->GetMethodID(env, type, "onEvent", "(J[B[B)V");
    if (!on_event_method) return JNI_ERR;
    static const JNINativeMethod methods[] = {
        {"version", "()I", (void *)jni_version},
        {"openEngine", "(L" SELF ";[B[B[B[B[B[B[I)J", (void *)jni_open_engine},
        {"closeEngine", "(J)I", (void *)jni_close_engine},
        {"openSession", "(J[B[B[I)J", (void *)jni_open_session},
        {"closeSession", "(J)I", (void *)jni_close_session},
        {"send", "(J[B[B[I)J", (void *)jni_send},
        {"counts", "([I)V", (void *)jni_counts},
    };
    if ((*env)->RegisterNatives(env, type, methods, sizeof methods / sizeof *methods) != JNI_OK) return JNI_ERR;
    /* Apart: a program written before it does not declare it. */
    static const JNINativeMethod later[] = {{"ask", "([B[B[I)[B", (void *)jni_ask}};
    if ((*env)->RegisterNatives(env, type, later, 1) != JNI_OK) (*env)->ExceptionClear(env);
    return JNI_VERSION_1_6;
}
