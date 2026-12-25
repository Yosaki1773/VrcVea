// ArcPracticeProbe.mm
// Minimal Phase-0 verification dylib for original.ipa (Arcaea iOS 6.0.0, ARM64).
// Verifies on a real (including non-jailbroken sideloaded) iOS device:
//   1. LC_LOAD_DYLIB injection loads cleanly without startup crash.
//   2. Writable __DATA vtable observation on GameScene works without modifying __TEXT.
//   3. Pass-through UIKit floating Practice Probe overlay displays live chartTimeMs
//      without interfering with Cocos2d-x multi-touch gameplay.

#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <mach-o/dyld.h>
#import <objc/runtime.h>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cxxabi.h>
#include <dlfcn.h>
#include <exception>
#include <execinfo.h>
#include <fcntl.h>
#include <unistd.h>

namespace {

// Verified unslid ARM64 addresses in Arc-mobile (Arcaea iOS 6.0.0, moe.low.arc.v5)
constexpr uintptr_t kGameSceneVtableInitSlot     = 0x10106b7a8ULL; // GameScene vtable[155] (+0x4d8)
constexpr uintptr_t kGameSceneInitExpected       = 0x100991fe8ULL;

constexpr uintptr_t kGameSceneVtableVisitSlot    = 0x10106b608ULL; // GameScene vtable[103] (+0x338)
constexpr uintptr_t kGameSceneVisitExpected      = 0x100997920ULL;

constexpr uintptr_t kGameSceneVtableDtorSlot     = 0x10106b2d8ULL; // GameScene vtable[1]   (+0x008)
constexpr uintptr_t kGameSceneDtorExpected       = 0x10099a708ULL;

constexpr uintptr_t kGlobalChartTimeMsAddr       = 0x101156710ULL; // int32_t updated every frame by GameModel::update
constexpr uintptr_t kGameSceneModelOffset        = 0x398ULL;       // GameModel* inside GameScene

using GameSceneInitFn  = bool (*)(void* self);
using GameSceneVisitFn = void (*)(void* self, void* a1, void* a2, uint64_t a3, void* a4);
using GameSceneDtorFn  = void (*)(void* self);

GameSceneInitFn  gOrigGameSceneInit  = nullptr;
GameSceneVisitFn gOrigGameSceneVisit = nullptr;
GameSceneDtorFn  gOrigGameSceneDtor  = nullptr;

intptr_t gMainImageSlide = 0;
char gProbeLogPathC[1024] = {0};
std::terminate_handler gOrigTerminateHandler = nullptr;
NSUncaughtExceptionHandler* gOrigObjCUncaughtHandler = nullptr;
std::atomic<bool> gVtableHooksInstalled{false};
std::atomic<bool> gVersionMatched{false};
std::atomic<void*> gActiveGameScene{nullptr};
std::atomic<void*> gActiveGameModel{nullptr};
std::atomic<int32_t> gLastChartTimeMs{-999999};
std::atomic<uint64_t> gSceneEnterCount{0};
std::atomic<uint64_t> gSceneExitCount{0};
std::atomic<uint64_t> gFrameCount{0};
std::atomic<uint32_t> gExcLogCount{0};

NSString* ProbeLogPath() {
    NSArray<NSString*>* dirs = NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES);
    NSString* docs = dirs.firstObject ?: NSTemporaryDirectory();
    return [docs stringByAppendingPathComponent:@"arc_practice_probe.log"];
}

void InitProbeLogPathCache() {
    NSString* p = ProbeLogPath();
    if (p) {
        strlcpy(gProbeLogPathC, p.fileSystemRepresentation, sizeof(gProbeLogPathC));
    }
}

void WriteRawSync(const char* text) {
    if (!text || gProbeLogPathC[0] == '\0') return;
    int fd = open(gProbeLogPathC, O_WRONLY | O_CREAT | O_APPEND, 0644);
    if (fd >= 0) {
        size_t len = strlen(text);
        if (len > 0) {
            (void)write(fd, text, len);
        }
        fsync(fd);
        close(fd);
    }
}

void AppendProbeLog(NSString* line) {
    if (gProbeLogPathC[0] == '\0') {
        InitProbeLogPathCache();
    }
    NSString* ts = [NSString stringWithFormat:@"[%.3f] %@\n", CFAbsoluteTimeGetCurrent(), line];
    NSLog(@"[ArcPracticeProbe] %@", line);
    WriteRawSync(ts.UTF8String);
}

void WriteBacktraceSync(const char* tag) {
    void* frames[32];
    int count = backtrace(frames, 32);
    char header[128];
    snprintf(header, sizeof(header), "[%.3f] %s backtrace (%d frames, slide=0x%lx):\n",
             CFAbsoluteTimeGetCurrent(), tag, count, static_cast<unsigned long>(gMainImageSlide));
    WriteRawSync(header);
    for (int i = 0; i < count; ++i) {
        Dl_info info{};
        char line[384];
        uintptr_t addr = reinterpret_cast<uintptr_t>(frames[i]);
        if (dladdr(frames[i], &info) && info.dli_fname) {
            const char* base = strrchr(info.dli_fname, '/');
            const char* img = base ? base + 1 : info.dli_fname;
            uintptr_t off = addr - reinterpret_cast<uintptr_t>(info.dli_fbase);
            snprintf(line, sizeof(line), "  #%02d %s + 0x%lx (%s)\n",
                     i, img, static_cast<unsigned long>(off), info.dli_sname ? info.dli_sname : "?");
        } else {
            snprintf(line, sizeof(line), "  #%02d 0x%lx\n", i, static_cast<unsigned long>(addr));
        }
        WriteRawSync(line);
    }
}

void ProbeUncaughtObjCExceptionHandler(NSException* exc) {
    static std::atomic<bool> logged{false};
    if (!logged.exchange(true)) {
        NSString* msg = [NSString stringWithFormat:
            @"=== UNCAUGHT NSException ===\nName: %@\nReason: %@\nUserInfo: %@\nCallStack:\n%@",
            exc.name, exc.reason, exc.userInfo, exc.callStackSymbols];
        AppendProbeLog(msg);
        WriteBacktraceSync("UncaughtNSException");
    }
    if (gOrigObjCUncaughtHandler) {
        gOrigObjCUncaughtHandler(exc);
    }
}

void ProbeTerminateHandler() {
    static std::atomic<bool> inTerminate{false};
    if (!inTerminate.exchange(true)) {
        WriteRawSync("=== std::terminate() ENTERED ===\n");
        std::type_info* ti = abi::__cxa_current_exception_type();
        if (ti) {
            int status = 0;
            char* demangled = abi::__cxa_demangle(ti->name(), nullptr, nullptr, &status);
            char buf[512];
            snprintf(buf, sizeof(buf), "[TERMINATE] current_exception_type: %s (raw=%s)\n",
                     (status == 0 && demangled) ? demangled : ti->name(), ti->name());
            WriteRawSync(buf);
            if (demangled) free(demangled);
        } else {
            WriteRawSync("[TERMINATE] current_exception_type: (null)\n");
        }

        if (auto eptr = std::current_exception()) {
            try {
                @try {
                    std::rethrow_exception(eptr);
                } @catch (NSException* exc) {
                    NSString* detail = [NSString stringWithFormat:
                        @"[TERMINATE] NSException name=%@ reason=%@\nUserInfo=%@\nStack:\n%@\n",
                        exc.name, exc.reason, exc.userInfo, exc.callStackSymbols];
                    WriteRawSync(detail.UTF8String);
                } @catch (id obj) {
                    NSString* detail = [NSString stringWithFormat:@"[TERMINATE] ObjC id=%@\n", obj];
                    WriteRawSync(detail.UTF8String);
                }
            } catch (const std::exception& e) {
                char buf[512];
                snprintf(buf, sizeof(buf), "[TERMINATE] std::exception what='%s'\n",
                         e.what() ? e.what() : "(null)");
                WriteRawSync(buf);
            } catch (const char* s) {
                char buf[512];
                snprintf(buf, sizeof(buf), "[TERMINATE] const char*='%s'\n", s ? s : "(null)");
                WriteRawSync(buf);
            } catch (...) {
                WriteRawSync("[TERMINATE] non-std::exception C++ object caught\n");
            }
        }
        WriteBacktraceSync("std::terminate");
    }

    if (gOrigTerminateHandler) {
        gOrigTerminateHandler();
    }
    abort();
}

int32_t ReadGlobalChartTimeMs() {
    if (!gVersionMatched.load(std::memory_order_relaxed)) {
        return -999999;
    }
    const auto* ptr = reinterpret_cast<const int32_t*>(
        static_cast<uintptr_t>(gMainImageSlide) + kGlobalChartTimeMsAddr);
    return *ptr;
}

bool HookedGameSceneInit(void* self) {
    bool ok = gOrigGameSceneInit ? gOrigGameSceneInit(self) : false;
    if (ok && self) {
        gActiveGameScene.store(self, std::memory_order_relaxed);
        void* model = *reinterpret_cast<void**>(reinterpret_cast<uintptr_t>(self) + kGameSceneModelOffset);
        gActiveGameModel.store(model, std::memory_order_relaxed);
        uint64_t n = gSceneEnterCount.fetch_add(1, std::memory_order_relaxed) + 1;
        AppendProbeLog([NSString stringWithFormat:@"GameScene::init OK (#%llu) scene=%p model=%p", n, self, model]);
    }
    return ok;
}

void HookedGameSceneVisit(void* self, void* a1, void* a2, uint64_t a3, void* a4) {
    if (gOrigGameSceneVisit) {
        gOrigGameSceneVisit(self, a1, a2, a3, a4);
    }
    if (self) {
        gActiveGameScene.store(self, std::memory_order_relaxed);
        void* model = *reinterpret_cast<void**>(reinterpret_cast<uintptr_t>(self) + kGameSceneModelOffset);
        gActiveGameModel.store(model, std::memory_order_relaxed);
        gLastChartTimeMs.store(ReadGlobalChartTimeMs(), std::memory_order_relaxed);
        gFrameCount.fetch_add(1, std::memory_order_relaxed);
    }
}

void HookedGameSceneDtor(void* self) {
    if (self && gActiveGameScene.load(std::memory_order_relaxed) == self) {
        gActiveGameScene.store(nullptr, std::memory_order_relaxed);
        gActiveGameModel.store(nullptr, std::memory_order_relaxed);
        uint64_t n = gSceneExitCount.fetch_add(1, std::memory_order_relaxed) + 1;
        AppendProbeLog([NSString stringWithFormat:@"~GameScene (#%llu) scene=%p frames=%llu",
                        n, self, gFrameCount.load(std::memory_order_relaxed)]);
    }
    if (gOrigGameSceneDtor) {
        gOrigGameSceneDtor(self);
    }
}

void InstallVtableProbeHooks() {
    gMainImageSlide = _dyld_get_image_vmaddr_slide(0);
    const char* imgName = _dyld_get_image_name(0);
    AppendProbeLog([NSString stringWithFormat:@"Main image: %s slide=0x%lx",
                    imgName ? imgName : "(null)", static_cast<unsigned long>(gMainImageSlide)]);

    auto** initSlot  = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + kGameSceneVtableInitSlot);
    auto** visitSlot = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + kGameSceneVtableVisitSlot);
    auto** dtorSlot  = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + kGameSceneVtableDtorSlot);

    const uintptr_t actualInit  = reinterpret_cast<uintptr_t>(*initSlot)  - static_cast<uintptr_t>(gMainImageSlide);
    const uintptr_t actualVisit = reinterpret_cast<uintptr_t>(*visitSlot) - static_cast<uintptr_t>(gMainImageSlide);
    const uintptr_t actualDtor  = reinterpret_cast<uintptr_t>(*dtorSlot)  - static_cast<uintptr_t>(gMainImageSlide);

    const bool matched = (actualInit == kGameSceneInitExpected)
                      && (actualVisit == kGameSceneVisitExpected)
                      && (actualDtor == kGameSceneDtorExpected);
    gVersionMatched.store(matched, std::memory_order_relaxed);

    if (!matched) {
        AppendProbeLog([NSString stringWithFormat:
            @"Vtable mismatch (skipping hooks safely): init=0x%llx visit=0x%llx dtor=0x%llx",
            static_cast<unsigned long long>(actualInit),
            static_cast<unsigned long long>(actualVisit),
            static_cast<unsigned long long>(actualDtor)]);
        return;
    }

    gOrigGameSceneInit  = reinterpret_cast<GameSceneInitFn>(*initSlot);
    gOrigGameSceneVisit = reinterpret_cast<GameSceneVisitFn>(*visitSlot);
    gOrigGameSceneDtor  = reinterpret_cast<GameSceneDtorFn>(*dtorSlot);

    // __DATA,__const is mapped RW (initprot=3) in Arc-mobile 6.0.0; no W^X violation.
    *initSlot  = reinterpret_cast<void*>(&HookedGameSceneInit);
    *visitSlot = reinterpret_cast<void*>(&HookedGameSceneVisit);
    *dtorSlot  = reinterpret_cast<void*>(&HookedGameSceneDtor);

    gVtableHooksInstalled.store(true, std::memory_order_relaxed);
    AppendProbeLog(@"Installed GameScene __DATA vtable probe hooks (init/visit/dtor) cleanly.");
}

} // namespace

// Pass-through container so gameplay multi-touch is NEVER blocked outside the pill button.
@interface ArcProbePassThroughView : UIView
@end

@implementation ArcProbePassThroughView
- (UIView*)hitTest:(CGPoint)point withEvent:(UIEvent*)event {
    UIView* hit = [super hitTest:point withEvent:event];
    return (hit == self) ? nil : hit;
}
@end

@interface ArcPracticeProbeOverlay : NSObject
@property (nonatomic, strong) ArcProbePassThroughView* containerView;
@property (nonatomic, strong) UIButton* pillButton;
@property (nonatomic, strong) NSTimer* refreshTimer;
+ (instancetype)shared;
- (void)attachIfNeeded;
@end

@implementation ArcPracticeProbeOverlay

+ (instancetype)shared {
    static ArcPracticeProbeOverlay* inst = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        inst = [[ArcPracticeProbeOverlay alloc] init];
    });
    return inst;
}

- (UIWindow*)activeKeyWindow {
    UIApplication* app = [UIApplication sharedApplication];
    if (@available(iOS 13.0, *)) {
        for (UIScene* scene in app.connectedScenes) {
            if (scene.activationState != UISceneActivationStateForegroundActive) continue;
            if (![scene isKindOfClass:[UIWindowScene class]]) continue;
            UIWindowScene* ws = (UIWindowScene*)scene;
            for (UIWindow* w in ws.windows) {
                if (w.isKeyWindow) return w;
            }
            if (ws.windows.firstObject) return ws.windows.firstObject;
        }
    }
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    return app.keyWindow ?: app.windows.firstObject;
#pragma clang diagnostic pop
}

- (void)attachIfNeeded {
    if (self.containerView.superview != nil) return;
    UIWindow* window = [self activeKeyWindow];
    if (!window) return;

    ArcProbePassThroughView* container = [[ArcProbePassThroughView alloc] initWithFrame:window.bounds];
    container.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    container.backgroundColor = [UIColor clearColor];
    container.userInteractionEnabled = YES;

    UIButton* pill = [UIButton buttonWithType:UIButtonTypeSystem];
    pill.translatesAutoresizingMaskIntoConstraints = NO;
    pill.backgroundColor = [[UIColor blackColor] colorWithAlphaComponent:0.58];
    [pill setTitleColor:[UIColor colorWithRed:0.45 green:0.95 blue:0.85 alpha:1.0] forState:UIControlStateNormal];
    pill.titleLabel.font = [UIFont monospacedDigitSystemFontOfSize:11.0 weight:UIFontWeightSemibold];
    pill.layer.cornerRadius = 12.0;
    pill.layer.borderWidth = 1.0;
    pill.layer.borderColor = [[UIColor colorWithRed:0.45 green:0.95 blue:0.85 alpha:0.6] CGColor];
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    pill.contentEdgeInsets = UIEdgeInsetsMake(4.0, 10.0, 4.0, 10.0);
#pragma clang diagnostic pop
    [pill setTitle:@"PROBE OK" forState:UIControlStateNormal];
    [pill addTarget:self action:@selector(onPillTapped) forControlEvents:UIControlEventTouchUpInside];

    // Allow dragging the pill out of the way if it overlaps any HUD element
    UIPanGestureRecognizer* pan = [[UIPanGestureRecognizer alloc] initWithTarget:self action:@selector(onPillDragged:)];
    [pill addGestureRecognizer:pan];

    [container addSubview:pill];
    [window addSubview:container];

    UILayoutGuide* safe = window.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [pill.topAnchor constraintEqualToAnchor:safe.topAnchor constant:6.0],
        [pill.centerXAnchor constraintEqualToAnchor:safe.centerXAnchor]
    ]];

    self.containerView = container;
    self.pillButton = pill;

    self.refreshTimer = [NSTimer scheduledTimerWithTimeInterval:0.2
                                                         target:self
                                                       selector:@selector(refreshBadge)
                                                       userInfo:nil
                                                        repeats:YES];
    AppendProbeLog([NSString stringWithFormat:@"UIKit pass-through probe pill attached to window=%p", window]);
}

- (void)onPillDragged:(UIPanGestureRecognizer*)gr {
    UIView* view = gr.view;
    if (!view || !self.containerView) return;
    CGPoint delta = [gr translationInView:self.containerView];
    view.transform = CGAffineTransformTranslate(view.transform, delta.x, delta.y);
    [gr setTranslation:CGPointZero inView:self.containerView];
}

- (void)refreshBadge {
    if (!self.pillButton) return;
    void* scene = gActiveGameScene.load(std::memory_order_relaxed);
    if (scene != nullptr) {
        int32_t ms = gLastChartTimeMs.load(std::memory_order_relaxed);
        int32_t absMs = ms < 0 ? -ms : ms;
        int32_t sec = absMs / 1000;
        int32_t tenths = (absMs % 1000) / 100;
        NSString* sign = ms < 0 ? @"-" : @"";
        NSString* title = [NSString stringWithFormat:@"PRACTICE %@%02d:%02d.%d", sign, sec / 60, sec % 60, tenths];
        [self.pillButton setTitle:title forState:UIControlStateNormal];
    } else if (gVtableHooksInstalled.load(std::memory_order_relaxed)) {
        [self.pillButton setTitle:@"PRACTICE READY" forState:UIControlStateNormal];
    } else {
        [self.pillButton setTitle:@"PROBE (NO HOOK)" forState:UIControlStateNormal];
    }
}

- (void)onPillTapped {
    UIWindow* window = [self activeKeyWindow];
    UIViewController* root = window.rootViewController;
    while (root.presentedViewController) {
        root = root.presentedViewController;
    }
    if (!root) return;

    NSString* msg = [NSString stringWithFormat:
        @"Dylib: Loaded (ARM64)\n"
        @"ASLR Slide: 0x%lx\n"
        @"Version 6.0.0 Match: %@\n"
        @"__DATA Vtable Hooks: %@\n"
        @"Active GameScene: %p\n"
        @"Active GameModel: %p\n"
        @"Live ChartTime: %d ms\n"
        @"Song Enters / Exits: %llu / %llu\n"
        @"Observed Frames: %llu\n\n"
        @"Log: Files app -> Arcaea -> arc_practice_probe.log",
        static_cast<unsigned long>(gMainImageSlide),
        gVersionMatched.load() ? @"YES" : @"NO",
        gVtableHooksInstalled.load() ? @"ACTIVE (0 bytes __TEXT touched)" : @"SKIPPED",
        gActiveGameScene.load(),
        gActiveGameModel.load(),
        gLastChartTimeMs.load(),
        gSceneEnterCount.load(),
        gSceneExitCount.load(),
        gFrameCount.load()];

    UIAlertController* alert = [UIAlertController alertControllerWithTitle:@"ArcPractice iOS Probe"
                                                                   message:msg
                                                            preferredStyle:UIAlertControllerStyleAlert];
    [alert addAction:[UIAlertAction actionWithTitle:@"OK" style:UIAlertActionStyleDefault handler:nil]];
    [root presentViewController:alert animated:YES completion:nil];
}

@end

@interface NSException (ArcPracticeProbeTrace)
- (instancetype)initWithName_arcProbe:(NSExceptionName)aName
                               reason:(NSString*)aReason
                             userInfo:(NSDictionary*)aUserInfo NS_METHOD_FAMILY(init);
@end

@implementation NSException (ArcPracticeProbeTrace)

- (instancetype)initWithName_arcProbe:(NSExceptionName)aName
                               reason:(NSString*)aReason
                             userInfo:(NSDictionary*)aUserInfo {
    id result = [self initWithName_arcProbe:aName reason:aReason userInfo:aUserInfo];
    static thread_local bool sInHook = false;
    if (!sInHook && gExcLogCount.fetch_add(1, std::memory_order_relaxed) < 12) {
        sInHook = true;
        AppendProbeLog([NSString stringWithFormat:
            @"[NSException init] name=%@ reason=%@ userInfo=%@", aName, aReason, aUserInfo]);
        WriteBacktraceSync("NSExceptionInit");
        sInHook = false;
    }
    return result;
}

@end

static void InstallCrashDiagnostics() {
    gOrigObjCUncaughtHandler = NSGetUncaughtExceptionHandler();
    NSSetUncaughtExceptionHandler(&ProbeUncaughtObjCExceptionHandler);

    gOrigTerminateHandler = std::set_terminate(&ProbeTerminateHandler);

    Method orig = class_getInstanceMethod([NSException class], @selector(initWithName:reason:userInfo:));
    Method swiz = class_getInstanceMethod([NSException class], @selector(initWithName_arcProbe:reason:userInfo:));
    if (orig && swiz) {
        method_exchangeImplementations(orig, swiz);
    }
    AppendProbeLog(@"Installed crash diagnostics (NSException init trace + uncaught + std::terminate).");
}

__attribute__((constructor))
static void ArcPracticeProbeEntry() {
    @autoreleasepool {
        InitProbeLogPathCache();
        AppendProbeLog(@"=== ArcPracticeProbe dylib constructor entered (v2 crash-diag) ===");
        InstallCrashDiagnostics();
        InstallVtableProbeHooks();

        [[NSNotificationCenter defaultCenter]
            addObserverForName:UIApplicationDidFinishLaunchingNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(__unused NSNotification* note) {
            AppendProbeLog(@"UIApplicationDidFinishLaunchingNotification received.");
        }];

        // Wait until UIApplication finishes creating its key window, then attach the pass-through badge.
        [[NSNotificationCenter defaultCenter]
            addObserverForName:UIApplicationDidBecomeActiveNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(__unused NSNotification* note) {
            AppendProbeLog(@"UIApplicationDidBecomeActiveNotification received.");
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.8 * NSEC_PER_SEC)),
                           dispatch_get_main_queue(), ^{
                [[ArcPracticeProbeOverlay shared] attachIfNeeded];
            });
        }];
    }
}
