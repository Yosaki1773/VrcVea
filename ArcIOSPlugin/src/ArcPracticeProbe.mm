// ArcPracticeProbe.mm
// Phase-1 Practice Control plugin for original.ipa (Arcaea iOS 6.0.0, ARM64).
// Architecture:
//   - 100% writable __DATA vtable hooks (GameScene init/visit/dtor/onSongFinished) -> 0 bytes __TEXT touched.
//   - Direct calls to statically linked FMOD C++ API for rate/pitch, dual-DSP pitch preservation, pause & seek.
//   - Pass-through UIKit floating pill + translucent Practice Control Panel (never blocks gameplay multi-touch).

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

#include "ArcPracticeEngine.h"

namespace {

using namespace arc_practice;

using GameSceneInitFn   = bool (*)(void* self);
using GameSceneVisitFn  = void (*)(void* self, void* a1, void* a2, uint64_t a3, void* a4);
using GameSceneDtorFn   = void (*)(void* self);
using GameSceneFinishFn = void (*)(void* delegateSelf, uint32_t cleared);

GameSceneInitFn   gOrigGameSceneInit   = nullptr;
GameSceneVisitFn  gOrigGameSceneVisit  = nullptr;
GameSceneDtorFn   gOrigGameSceneDtor   = nullptr;
GameSceneFinishFn gOrigGameSceneFinish = nullptr;

intptr_t gMainImageSlide = 0;
char gProbeLogPathC[1024] = {0};
std::terminate_handler gOrigTerminateHandler = nullptr;
NSUncaughtExceptionHandler* gOrigObjCUncaughtHandler = nullptr;
std::atomic<bool> gVtableHooksInstalled{false};
std::atomic<bool> gVersionMatched{false};
std::atomic<uint32_t> gExcLogCount{0};

// Meyer's singleton avoids static-init-order overwrite after __attribute__((constructor))
PracticeEngine& Engine() {
    static PracticeEngine* inst = new PracticeEngine();
    return *inst;
}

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
    NSLog(@"[ArcPractice] %@", line);
    WriteRawSync(ts.UTF8String);
}

void WriteBacktraceSync(const char* tag) {
    void* frames[28];
    int count = backtrace(frames, 28);
    char header[128];
    snprintf(header, sizeof(header), "[%.3f] %s backtrace (%d frames, slide=0x%lx):\n",
             CFAbsoluteTimeGetCurrent(), tag, count, static_cast<unsigned long>(gMainImageSlide));
    WriteRawSync(header);
    for (int i = 0; i < count; ++i) {
        Dl_info info{};
        char line[384];
        uintptr_t a = reinterpret_cast<uintptr_t>(frames[i]);
        if (dladdr(frames[i], &info) && info.dli_fname) {
            const char* base = strrchr(info.dli_fname, '/');
            const char* img = base ? base + 1 : info.dli_fname;
            uintptr_t off = a - reinterpret_cast<uintptr_t>(info.dli_fbase);
            snprintf(line, sizeof(line), "  #%02d %s + 0x%lx (%s)\n",
                     i, img, static_cast<unsigned long>(off), info.dli_sname ? info.dli_sname : "?");
        } else {
            snprintf(line, sizeof(line), "  #%02d 0x%lx\n", i, static_cast<unsigned long>(a));
        }
        WriteRawSync(line);
    }
}

void ProbeUncaughtObjCExceptionHandler(NSException* exc) {
    static std::atomic<bool> logged{false};
    if (!logged.exchange(true)) {
        NSString* msg = [NSString stringWithFormat:
            @"=== UNCAUGHT NSException ===\nName: %@\nReason: %@\nCallStack:\n%@",
            exc.name, exc.reason, exc.callStackSymbols];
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
            snprintf(buf, sizeof(buf), "[TERMINATE] exception_type: %s\n",
                     (status == 0 && demangled) ? demangled : ti->name());
            WriteRawSync(buf);
            if (demangled) free(demangled);
        }
        if (auto eptr = std::current_exception()) {
            try {
                @try {
                    std::rethrow_exception(eptr);
                } @catch (NSException* exc) {
                    NSString* detail = [NSString stringWithFormat:
                        @"[TERMINATE] NSException name=%@ reason=%@\nStack:\n%@\n",
                        exc.name, exc.reason, exc.callStackSymbols];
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
                WriteRawSync("[TERMINATE] unknown C++ exception\n");
            }
        }
        WriteBacktraceSync("std::terminate");
    }
    if (gOrigTerminateHandler) {
        gOrigTerminateHandler();
    }
    abort();
}

void LoadPersistedConfig() {
    NSUserDefaults* ud = [NSUserDefaults standardUserDefaults];
    if ([ud objectForKey:@"arc_practice_enabled"]) {
        Engine().config.enabled.store([ud boolForKey:@"arc_practice_enabled"]);
    }
    if ([ud objectForKey:@"arc_practice_speed"]) {
        float s = [ud floatForKey:@"arc_practice_speed"];
        if (std::isfinite(s) && s >= 0.25f && s <= 2.0f) {
            Engine().config.speed.store(s);
        }
    }
    if ([ud objectForKey:@"arc_practice_preserve_pitch"]) {
        Engine().config.preservePitch.store([ud boolForKey:@"arc_practice_preserve_pitch"]);
    }
    if ([ud objectForKey:@"arc_practice_fixed_flow"]) {
        Engine().config.fixedFlow.store([ud boolForKey:@"arc_practice_fixed_flow"]);
    }
    if ([ud objectForKey:@"arc_practice_lead_in"]) {
        Engine().config.leadInEnabled.store([ud boolForKey:@"arc_practice_lead_in"]);
    }
    if ([ud objectForKey:@"arc_practice_no_fail"]) {
        Engine().config.noFail.store([ud boolForKey:@"arc_practice_no_fail"]);
    }
}

void SavePersistedConfig() {
    NSUserDefaults* ud = [NSUserDefaults standardUserDefaults];
    [ud setBool:Engine().config.enabled.load() forKey:@"arc_practice_enabled"];
    [ud setFloat:Engine().config.speed.load() forKey:@"arc_practice_speed"];
    [ud setBool:Engine().config.preservePitch.load() forKey:@"arc_practice_preserve_pitch"];
    [ud setBool:Engine().config.fixedFlow.load() forKey:@"arc_practice_fixed_flow"];
    [ud setBool:Engine().config.leadInEnabled.load() forKey:@"arc_practice_lead_in"];
    [ud setBool:Engine().config.noFail.load() forKey:@"arc_practice_no_fail"];
}

// ============================================================================
// Writable __DATA vtable hook trampolines
// ============================================================================
bool HookedGameSceneInit(void* self) {
    Engine().setSlide(gMainImageSlide);
    Engine().onBeforeSceneInit(self);
    bool ok = gOrigGameSceneInit ? gOrigGameSceneInit(self) : false;
    if (ok && self) {
        Engine().onAfterSceneInit(self);
        auto st = Engine().snapshot();
        AppendProbeLog([NSString stringWithFormat:
            @"GameScene::init OK scene=%p dur=%dms enabled=%d speed=%.2fx fixedFlow=%d A=%d B=%d",
            self, st.durationMs, Engine().config.enabled.load() ? 1 : 0,
            Engine().config.speed.load(), Engine().config.fixedFlow.load() ? 1 : 0,
            Engine().config.loopAMs.load(), Engine().config.loopBMs.load()]);
    }
    return ok;
}

void HookedGameSceneVisit(void* self, void* a1, void* a2, uint64_t a3, void* a4) {
    Engine().onBeforeSceneVisit(self);
    if (gOrigGameSceneVisit) {
        gOrigGameSceneVisit(self, a1, a2, a3, a4);
    }
    Engine().onAfterSceneVisit(self);
}

void HookedGameSceneDtor(void* self) {
    if (self && Engine().activeScene.load(std::memory_order_relaxed) == self) {
        AppendProbeLog([NSString stringWithFormat:@"~GameScene scene=%p frames=%llu rounds=%u",
                        self, Engine().frameCount.load(), Engine().rounds.load()]);
    }
    Engine().onSceneDestroy(self);
    if (gOrigGameSceneDtor) {
        gOrigGameSceneDtor(self);
    }
}

void HookedGameSceneFinished(void* delegateSelf, uint32_t cleared) {
    void* scene = reinterpret_cast<char*>(delegateSelf) - addr::kGameSceneDelegateThisDelta;
    if (Engine().onSongFinished(scene)) {
        AppendProbeLog([NSString stringWithFormat:@"Intercepted onSongFinished (cleared=%u) for practice safety.", cleared]);
        return;
    }
    if (gOrigGameSceneFinish) {
        gOrigGameSceneFinish(delegateSelf, cleared);
    }
}

void InstallVtableHooks() {
    gMainImageSlide = _dyld_get_image_vmaddr_slide(0);
    Engine().setSlide(gMainImageSlide);
    const char* imgName = _dyld_get_image_name(0);
    AppendProbeLog([NSString stringWithFormat:@"Main image: %s slide=0x%lx",
                    imgName ? imgName : "(null)", static_cast<unsigned long>(gMainImageSlide)]);

    auto** initSlot   = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + addr::kGameSceneVtableInitSlot);
    auto** visitSlot  = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + addr::kGameSceneVtableVisitSlot);
    auto** dtorSlot   = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + addr::kGameSceneVtableDtorSlot);
    auto** finishSlot = reinterpret_cast<void**>(static_cast<uintptr_t>(gMainImageSlide) + addr::kGameSceneVtableFinishSlot);

    const uintptr_t actualInit   = reinterpret_cast<uintptr_t>(*initSlot)   - static_cast<uintptr_t>(gMainImageSlide);
    const uintptr_t actualVisit  = reinterpret_cast<uintptr_t>(*visitSlot)  - static_cast<uintptr_t>(gMainImageSlide);
    const uintptr_t actualDtor   = reinterpret_cast<uintptr_t>(*dtorSlot)   - static_cast<uintptr_t>(gMainImageSlide);
    const uintptr_t actualFinish = reinterpret_cast<uintptr_t>(*finishSlot) - static_cast<uintptr_t>(gMainImageSlide);

    const bool matched = (actualInit == addr::kGameSceneInitExpected)
                      && (actualVisit == addr::kGameSceneVisitExpected)
                      && (actualDtor == addr::kGameSceneDtorExpected)
                      && (actualFinish == addr::kGameSceneFinishExpected);
    gVersionMatched.store(matched, std::memory_order_relaxed);

    if (!matched) {
        AppendProbeLog([NSString stringWithFormat:
            @"Vtable mismatch (skipping hooks safely): init=0x%llx visit=0x%llx dtor=0x%llx finish=0x%llx",
            static_cast<unsigned long long>(actualInit),
            static_cast<unsigned long long>(actualVisit),
            static_cast<unsigned long long>(actualDtor),
            static_cast<unsigned long long>(actualFinish)]);
        return;
    }

    gOrigGameSceneInit   = reinterpret_cast<GameSceneInitFn>(*initSlot);
    gOrigGameSceneVisit  = reinterpret_cast<GameSceneVisitFn>(*visitSlot);
    gOrigGameSceneDtor   = reinterpret_cast<GameSceneDtorFn>(*dtorSlot);
    gOrigGameSceneFinish = reinterpret_cast<GameSceneFinishFn>(*finishSlot);

    *initSlot   = reinterpret_cast<void*>(&HookedGameSceneInit);
    *visitSlot  = reinterpret_cast<void*>(&HookedGameSceneVisit);
    *dtorSlot   = reinterpret_cast<void*>(&HookedGameSceneDtor);
    *finishSlot = reinterpret_cast<void*>(&HookedGameSceneFinished);

    gVtableHooksInstalled.store(true, std::memory_order_relaxed);
    AppendProbeLog(@"Installed Phase-1 __DATA vtable hooks (init/visit/dtor/finish) cleanly.");
}

NSString* FormatMs(int32_t ms) {
    if (ms < 0) {
        int32_t a = -ms;
        return [NSString stringWithFormat:@"-%02d:%02d.%d", (a / 1000) / 60, (a / 1000) % 60, (a % 1000) / 100];
    }
    return [NSString stringWithFormat:@"%02d:%02d.%d", (ms / 1000) / 60, (ms / 1000) % 60, (ms % 1000) / 100];
}

} // namespace

// ============================================================================
// Pass-through UIKit Overlay + Native Translucent Practice Control Panel
// ============================================================================
@interface ArcProbePassThroughView : UIView
@end

@implementation ArcProbePassThroughView
- (UIView*)hitTest:(CGPoint)point withEvent:(UIEvent*)event {
    UIView* hit = [super hitTest:point withEvent:event];
    return (hit == self) ? nil : hit;
}
@end

@interface ArcPracticePanelController : NSObject
@property (nonatomic, strong) ArcProbePassThroughView* containerView;
@property (nonatomic, strong) UIButton* pillButton;
@property (nonatomic, strong) UIView* backdropView;
@property (nonatomic, strong) UIVisualEffectView* panelCard;
@property (nonatomic, strong) UILabel* headerStatusLabel;
@property (nonatomic, strong) UISwitch* enabledSwitch;
@property (nonatomic, strong) UILabel* speedValueLabel;
@property (nonatomic, strong) UISlider* speedSlider;
@property (nonatomic, strong) UISwitch* preservePitchSwitch;
@property (nonatomic, strong) UISwitch* fixedFlowSwitch;
@property (nonatomic, strong) UISwitch* loopSwitch;
@property (nonatomic, strong) UISwitch* leadInSwitch;
@property (nonatomic, strong) UISwitch* noFailSwitch;
@property (nonatomic, strong) UILabel* loopALabel;
@property (nonatomic, strong) UILabel* loopBLabel;
@property (nonatomic, strong) UISlider* loopASlider;
@property (nonatomic, strong) UISlider* loopBSlider;
@property (nonatomic, strong) NSTimer* refreshTimer;
@property (nonatomic, assign) BOOL panelVisible;
@property (nonatomic, assign) BOOL pausedByPanel;
+ (instancetype)shared;
- (void)attachIfNeeded;
@end

@implementation ArcPracticePanelController

+ (instancetype)shared {
    static ArcPracticePanelController* inst = nil;
    static dispatch_once_t onceToken;
    dispatch_once(&onceToken, ^{
        inst = [[ArcPracticePanelController alloc] init];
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

    // Floating draggable top pill
    UIButton* pill = [UIButton buttonWithType:UIButtonTypeSystem];
    pill.translatesAutoresizingMaskIntoConstraints = NO;
    pill.backgroundColor = [[UIColor blackColor] colorWithAlphaComponent:0.62];
    [pill setTitleColor:[UIColor colorWithRed:0.45 green:0.95 blue:0.85 alpha:1.0] forState:UIControlStateNormal];
    pill.titleLabel.font = [UIFont monospacedDigitSystemFontOfSize:11.5 weight:UIFontWeightSemibold];
    pill.layer.cornerRadius = 13.0;
    pill.layer.borderWidth = 1.0;
    pill.layer.borderColor = [[UIColor colorWithRed:0.45 green:0.95 blue:0.85 alpha:0.65] CGColor];
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    pill.contentEdgeInsets = UIEdgeInsetsMake(4.5, 11.0, 4.5, 11.0);
#pragma clang diagnostic pop
    [pill setTitle:@"PRACTICE READY" forState:UIControlStateNormal];
    [pill addTarget:self action:@selector(togglePanel) forControlEvents:UIControlEventTouchUpInside];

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

    [self buildPanelInContainer:container];

    self.refreshTimer = [NSTimer scheduledTimerWithTimeInterval:0.15
                                                         target:self
                                                       selector:@selector(refreshUI)
                                                       userInfo:nil
                                                        repeats:YES];
    AppendProbeLog([NSString stringWithFormat:@"Practice UIKit overlay attached to window=%p", window]);
}

- (UIButton*)makeChipButton:(NSString*)title action:(SEL)sel tag:(NSInteger)tag {
    UIButton* btn = [UIButton buttonWithType:UIButtonTypeSystem];
    btn.translatesAutoresizingMaskIntoConstraints = NO;
    [btn setTitle:title forState:UIControlStateNormal];
    [btn setTitleColor:[UIColor whiteColor] forState:UIControlStateNormal];
    btn.titleLabel.font = [UIFont monospacedDigitSystemFontOfSize:12.0 weight:UIFontWeightMedium];
    btn.backgroundColor = [[UIColor whiteColor] colorWithAlphaComponent:0.14];
    btn.layer.cornerRadius = 8.0;
    btn.tag = tag;
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    btn.contentEdgeInsets = UIEdgeInsetsMake(5.0, 8.0, 5.0, 8.0);
#pragma clang diagnostic pop
    [btn addTarget:self action:sel forControlEvents:UIControlEventTouchUpInside];
    return btn;
}

- (UIStackView*)makeToggleRow:(NSString*)title outSwitch:(UISwitch* __strong *)outSw action:(SEL)sel {
    UILabel* lbl = [[UILabel alloc] init];
    lbl.text = title;
    lbl.textColor = [UIColor colorWithWhite:0.94 alpha:1.0];
    lbl.font = [UIFont systemFontOfSize:13.5 weight:UIFontWeightMedium];

    UISwitch* sw = [[UISwitch alloc] init];
    sw.onTintColor = [UIColor colorWithRed:0.25 green:0.82 blue:0.74 alpha:1.0];
    sw.transform = CGAffineTransformMakeScale(0.84, 0.84);
    [sw addTarget:self action:sel forControlEvents:UIControlEventValueChanged];
    if (outSw) *outSw = sw;

    UIStackView* row = [[UIStackView alloc] initWithArrangedSubviews:@[lbl, sw]];
    row.axis = UILayoutConstraintAxisHorizontal;
    row.alignment = UIStackViewAlignmentCenter;
    row.distribution = UIStackViewDistributionEqualSpacing;
    return row;
}

- (void)buildPanelInContainer:(UIView*)container {
    UIView* backdrop = [[UIView alloc] initWithFrame:container.bounds];
    backdrop.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    backdrop.backgroundColor = [[UIColor blackColor] colorWithAlphaComponent:0.42];
    backdrop.hidden = YES;
    UITapGestureRecognizer* tapOut = [[UITapGestureRecognizer alloc] initWithTarget:self action:@selector(closePanel)];
    [backdrop addGestureRecognizer:tapOut];
    [container addSubview:backdrop];
    self.backdropView = backdrop;

    UIBlurEffect* blur = nil;
    if (@available(iOS 13.0, *)) {
        blur = [UIBlurEffect effectWithStyle:UIBlurEffectStyleSystemChromeMaterialDark];
    } else {
        blur = [UIBlurEffect effectWithStyle:UIBlurEffectStyleDark];
    }
    UIVisualEffectView* card = [[UIVisualEffectView alloc] initWithEffect:blur];
    card.translatesAutoresizingMaskIntoConstraints = NO;
    card.layer.cornerRadius = 18.0;
    card.layer.masksToBounds = YES;
    card.layer.borderWidth = 1.0;
    card.layer.borderColor = [[UIColor colorWithRed:0.45 green:0.95 blue:0.85 alpha:0.35] CGColor];
    card.hidden = YES;
    [container addSubview:card];
    self.panelCard = card;

    UIScrollView* scroll = [[UIScrollView alloc] init];
    scroll.translatesAutoresizingMaskIntoConstraints = NO;
    [card.contentView addSubview:scroll];

    UIStackView* stack = [[UIStackView alloc] init];
    stack.translatesAutoresizingMaskIntoConstraints = NO;
    stack.axis = UILayoutConstraintAxisVertical;
    stack.spacing = 10.0;
    [scroll addSubview:stack];

    // Header
    UILabel* title = [[UILabel alloc] init];
    title.text = @"ArcPractice 练习控制";
    title.textColor = [UIColor colorWithRed:0.48 green:0.96 blue:0.86 alpha:1.0];
    title.font = [UIFont systemFontOfSize:16.5 weight:UIFontWeightBold];

    UILabel* status = [[UILabel alloc] init];
    status.text = @"就绪";
    status.textColor = [UIColor colorWithWhite:0.75 alpha:1.0];
    status.font = [UIFont monospacedDigitSystemFontOfSize:11.5 weight:UIFontWeightRegular];
    self.headerStatusLabel = status;

    UIButton* closeBtn = [self makeChipButton:@"关闭" action:@selector(closePanel) tag:0];
    UIStackView* headLeft = [[UIStackView alloc] initWithArrangedSubviews:@[title, status]];
    headLeft.axis = UILayoutConstraintAxisVertical;
    headLeft.spacing = 2.0;
    UIStackView* headerRow = [[UIStackView alloc] initWithArrangedSubviews:@[headLeft, closeBtn]];
    headerRow.axis = UILayoutConstraintAxisHorizontal;
    headerRow.alignment = UIStackViewAlignmentCenter;
    headerRow.distribution = UIStackViewDistributionEqualSpacing;
    [stack addArrangedSubview:headerRow];

    // Master switch
    UISwitch* swEnabled = nil;
    [stack addArrangedSubview:[self makeToggleRow:@"启用练习模式 (自动防提交成绩)" outSwitch:&swEnabled action:@selector(onSwitchesChanged)]];
    self.enabledSwitch = swEnabled;

    // Speed section
    UILabel* speedHdr = [[UILabel alloc] init];
    speedHdr.text = @"倍速: 1.00x";
    speedHdr.textColor = [UIColor whiteColor];
    speedHdr.font = [UIFont monospacedDigitSystemFontOfSize:14.0 weight:UIFontWeightSemibold];
    self.speedValueLabel = speedHdr;
    [stack addArrangedSubview:speedHdr];

    UISlider* speedSlider = [[UISlider alloc] init];
    speedSlider.minimumValue = 0.25f;
    speedSlider.maximumValue = 2.00f;
    speedSlider.tintColor = [UIColor colorWithRed:0.35 green:0.90 blue:0.80 alpha:1.0];
    [speedSlider addTarget:self action:@selector(onSpeedSliderChanged:) forControlEvents:UIControlEventValueChanged];
    self.speedSlider = speedSlider;
    [stack addArrangedSubview:speedSlider];

    // Speed preset row
    NSArray<NSNumber*>* presets = @[@50, @75, @85, @100, @125, @150];
    NSMutableArray<UIView*>* presetBtns = [NSMutableArray array];
    for (NSNumber* p in presets) {
        NSString* lbl = [NSString stringWithFormat:@"%.2fx", p.intValue / 100.0f];
        [presetBtns addObject:[self makeChipButton:lbl action:@selector(onSpeedPresetTapped:) tag:p.integerValue]];
    }
    UIStackView* presetRow = [[UIStackView alloc] initWithArrangedSubviews:presetBtns];
    presetRow.axis = UILayoutConstraintAxisHorizontal;
    presetRow.spacing = 5.0;
    presetRow.distribution = UIStackViewDistributionFillEqually;
    [stack addArrangedSubview:presetRow];

    // Fine speed step row
    UIStackView* fineRow = [[UIStackView alloc] initWithArrangedSubviews:@[
        [self makeChipButton:@"-0.05" action:@selector(onSpeedDeltaTapped:) tag:-5],
        [self makeChipButton:@"-0.01" action:@selector(onSpeedDeltaTapped:) tag:-1],
        [self makeChipButton:@"+0.01" action:@selector(onSpeedDeltaTapped:) tag:1],
        [self makeChipButton:@"+0.05" action:@selector(onSpeedDeltaTapped:) tag:5],
    ]];
    fineRow.axis = UILayoutConstraintAxisHorizontal;
    fineRow.spacing = 6.0;
    fineRow.distribution = UIStackViewDistributionFillEqually;
    [stack addArrangedSubview:fineRow];

    // Audio & Flow toggles
    UISwitch *swPitch = nil, *swFlow = nil, *swNoFail = nil, *swLoop = nil, *swLead = nil;
    [stack addArrangedSubview:[self makeToggleRow:@"保持原调 (FMOD PitchShift DSP)" outSwitch:&swPitch action:@selector(onSwitchesChanged)]];
    [stack addArrangedSubview:[self makeToggleRow:@"固定谱面流速 (重开后生效)" outSwitch:&swFlow action:@selector(onSwitchesChanged)]];
    [stack addArrangedSubview:[self makeToggleRow:@"不死保护 (No-Fail)" outSwitch:&swNoFail action:@selector(onSwitchesChanged)]];
    [stack addArrangedSubview:[self makeToggleRow:@"A-B 区间循环" outSwitch:&swLoop action:@selector(onSwitchesChanged)]];
    [stack addArrangedSubview:[self makeToggleRow:@"起跳前 3 秒绝对预备" outSwitch:&swLead action:@selector(onSwitchesChanged)]];
    self.preservePitchSwitch = swPitch;
    self.fixedFlowSwitch = swFlow;
    self.noFailSwitch = swNoFail;
    self.loopSwitch = swLoop;
    self.leadInSwitch = swLead;

    // A point
    UILabel* aLbl = [[UILabel alloc] init];
    aLbl.text = @"A 点 (起点): 00:00.0";
    aLbl.textColor = [UIColor colorWithRed:0.55 green:0.92 blue:1.0 alpha:1.0];
    aLbl.font = [UIFont monospacedDigitSystemFontOfSize:13.0 weight:UIFontWeightSemibold];
    self.loopALabel = aLbl;
    [stack addArrangedSubview:aLbl];

    UISlider* aSlider = [[UISlider alloc] init];
    aSlider.minimumValue = 0.0f;
    aSlider.maximumValue = 180000.0f;
    aSlider.tintColor = [UIColor colorWithRed:0.40 green:0.82 blue:1.0 alpha:1.0];
    [aSlider addTarget:self action:@selector(onLoopASliderChanged:) forControlEvents:UIControlEventValueChanged];
    self.loopASlider = aSlider;
    [stack addArrangedSubview:aSlider];

    UIStackView* aBtnRow = [[UIStackView alloc] initWithArrangedSubviews:@[
        [self makeChipButton:@"-5s" action:@selector(onLoopAButton:) tag:-5000],
        [self makeChipButton:@"-1s" action:@selector(onLoopAButton:) tag:-1000],
        [self makeChipButton:@"设为当前" action:@selector(onLoopAButton:) tag:999999],
        [self makeChipButton:@"+1s" action:@selector(onLoopAButton:) tag:1000],
        [self makeChipButton:@"+5s" action:@selector(onLoopAButton:) tag:5000],
    ]];
    aBtnRow.axis = UILayoutConstraintAxisHorizontal;
    aBtnRow.spacing = 5.0;
    aBtnRow.distribution = UIStackViewDistributionFillEqually;
    [stack addArrangedSubview:aBtnRow];

    // B point
    UILabel* bLbl = [[UILabel alloc] init];
    bLbl.text = @"B 点 (终点): 曲末";
    bLbl.textColor = [UIColor colorWithRed:1.0 green:0.72 blue:0.60 alpha:1.0];
    bLbl.font = [UIFont monospacedDigitSystemFontOfSize:13.0 weight:UIFontWeightSemibold];
    self.loopBLabel = bLbl;
    [stack addArrangedSubview:bLbl];

    UISlider* bSlider = [[UISlider alloc] init];
    bSlider.minimumValue = 0.0f;
    bSlider.maximumValue = 180000.0f;
    bSlider.tintColor = [UIColor colorWithRed:1.0 green:0.65 blue:0.50 alpha:1.0];
    [bSlider addTarget:self action:@selector(onLoopBSliderChanged:) forControlEvents:UIControlEventValueChanged];
    self.loopBSlider = bSlider;
    [stack addArrangedSubview:bSlider];

    UIStackView* bBtnRow = [[UIStackView alloc] initWithArrangedSubviews:@[
        [self makeChipButton:@"-5s" action:@selector(onLoopBButton:) tag:-5000],
        [self makeChipButton:@"-1s" action:@selector(onLoopBButton:) tag:-1000],
        [self makeChipButton:@"设为当前" action:@selector(onLoopBButton:) tag:999999],
        [self makeChipButton:@"+1s" action:@selector(onLoopBButton:) tag:1000],
        [self makeChipButton:@"+5s" action:@selector(onLoopBButton:) tag:5000],
    ]];
    bBtnRow.axis = UILayoutConstraintAxisHorizontal;
    bBtnRow.spacing = 5.0;
    bBtnRow.distribution = UIStackViewDistributionFillEqually;
    [stack addArrangedSubview:bBtnRow];

    // Action row
    UIButton* clearBtn = [self makeChipButton:@"清除区间 (全曲)" action:@selector(onClearLoopTapped) tag:0];
    UIButton* restartBtn = [self makeChipButton:@"重开 / 从 A 点起跳" action:@selector(onRestartTapped) tag:0];
    restartBtn.backgroundColor = [UIColor colorWithRed:0.18 green:0.66 blue:0.58 alpha:0.95];
    restartBtn.titleLabel.font = [UIFont systemFontOfSize:13.5 weight:UIFontWeightBold];

    UIStackView* actRow = [[UIStackView alloc] initWithArrangedSubviews:@[clearBtn, restartBtn]];
    actRow.axis = UILayoutConstraintAxisHorizontal;
    actRow.spacing = 8.0;
    actRow.distribution = UIStackViewDistributionFillEqually;
    [stack addArrangedSubview:actRow];

    // Layout constraints
    [NSLayoutConstraint activateConstraints:@[
        [card.centerXAnchor constraintEqualToAnchor:container.centerXAnchor],
        [card.centerYAnchor constraintEqualToAnchor:container.centerYAnchor],
        [card.widthAnchor constraintLessThanOrEqualToConstant:430.0],
        [card.widthAnchor constraintLessThanOrEqualToAnchor:container.widthAnchor constant:-28.0],
        [card.heightAnchor constraintLessThanOrEqualToAnchor:container.safeAreaLayoutGuide.heightAnchor constant:-28.0],

        [scroll.topAnchor constraintEqualToAnchor:card.contentView.topAnchor constant:14.0],
        [scroll.bottomAnchor constraintEqualToAnchor:card.contentView.bottomAnchor constant:-14.0],
        [scroll.leadingAnchor constraintEqualToAnchor:card.contentView.leadingAnchor constant:16.0],
        [scroll.trailingAnchor constraintEqualToAnchor:card.contentView.trailingAnchor constant:-16.0],

        [stack.topAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.topAnchor],
        [stack.bottomAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.bottomAnchor],
        [stack.leadingAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.leadingAnchor],
        [stack.trailingAnchor constraintEqualToAnchor:scroll.contentLayoutGuide.trailingAnchor],
        [stack.widthAnchor constraintEqualToAnchor:scroll.frameLayoutGuide.widthAnchor],
    ]];

    NSLayoutConstraint* prefWidth = [card.widthAnchor constraintEqualToConstant:410.0];
    prefWidth.priority = UILayoutPriorityDefaultHigh;
    prefWidth.active = YES;

    NSLayoutConstraint* heightFit = [scroll.heightAnchor constraintEqualToAnchor:stack.heightAnchor];
    heightFit.priority = UILayoutPriorityDefaultHigh;
    heightFit.active = YES;

    [self syncControlsFromEngine];
}

- (void)syncControlsFromEngine {
    auto st = Engine().snapshot();
    self.enabledSwitch.on = Engine().config.enabled.load();
    float spd = Engine().config.speed.load();
    self.speedSlider.value = spd;
    self.speedValueLabel.text = [NSString stringWithFormat:@"倍速: %.2fx", spd];
    self.preservePitchSwitch.on = Engine().config.preservePitch.load();
    self.fixedFlowSwitch.on = Engine().config.fixedFlow.load();
    self.noFailSwitch.on = Engine().config.noFail.load();
    self.loopSwitch.on = Engine().config.loopEnabled.load();
    self.leadInSwitch.on = Engine().config.leadInEnabled.load();

    int32_t maxDur = st.durationMs > 1000 ? st.durationMs : 240000;
    self.loopASlider.maximumValue = maxDur;
    self.loopBSlider.maximumValue = maxDur;
    int32_t aMs = std::clamp<int32_t>(Engine().config.loopAMs.load(), 0, maxDur);
    int32_t bMs = Engine().config.loopBMs.load();
    self.loopASlider.value = aMs;
    self.loopBSlider.value = (bMs > 0 && bMs <= maxDur) ? bMs : maxDur;
    self.loopALabel.text = [NSString stringWithFormat:@"A 点 (起点): %@", FormatMs(aMs)];
    self.loopBLabel.text = (bMs > 0 && bMs < maxDur)
        ? [NSString stringWithFormat:@"B 点 (终点): %@", FormatMs(bMs)]
        : [NSString stringWithFormat:@"B 点 (终点): 曲末 (%@)", FormatMs(maxDur)];
}

- (void)togglePanel {
    if (self.panelVisible) {
        [self closePanel];
    } else {
        [self openPanel];
    }
}

- (void)openPanel {
    self.panelVisible = YES;
    auto st = Engine().snapshot();
    if (st.inSong && !st.paused) {
        self.pausedByPanel = YES;
        Engine().pendingPauseCmd.store(1);
    } else {
        self.pausedByPanel = NO;
    }
    [self syncControlsFromEngine];
    self.backdropView.hidden = NO;
    self.panelCard.hidden = NO;
    [self.containerView bringSubviewToFront:self.backdropView];
    [self.containerView bringSubviewToFront:self.panelCard];
    [self.containerView bringSubviewToFront:self.pillButton];
}

- (void)closePanel {
    self.panelVisible = NO;
    self.backdropView.hidden = YES;
    self.panelCard.hidden = YES;
    if (self.pausedByPanel) {
        self.pausedByPanel = NO;
        Engine().pendingPauseCmd.store(2);
    }
}

- (void)onSwitchesChanged {
    Engine().config.enabled.store(self.enabledSwitch.isOn);
    Engine().config.preservePitch.store(self.preservePitchSwitch.isOn);
    Engine().config.fixedFlow.store(self.fixedFlowSwitch.isOn);
    Engine().config.noFail.store(self.noFailSwitch.isOn);
    Engine().config.loopEnabled.store(self.loopSwitch.isOn);
    Engine().config.leadInEnabled.store(self.leadInSwitch.isOn);
    SavePersistedConfig();
}

- (void)applySpeed:(float)raw {
    float q = std::round(std::clamp(raw, 0.25f, 2.00f) * 100.0f) / 100.0f;
    Engine().config.speed.store(q);
    self.speedSlider.value = q;
    self.speedValueLabel.text = [NSString stringWithFormat:@"倍速: %.2fx", q];
    SavePersistedConfig();
}

- (void)onSpeedSliderChanged:(UISlider*)slider {
    [self applySpeed:slider.value];
}

- (void)onSpeedPresetTapped:(UIButton*)btn {
    [self applySpeed:btn.tag / 100.0f];
}

- (void)onSpeedDeltaTapped:(UIButton*)btn {
    [self applySpeed:Engine().config.speed.load() + (btn.tag / 100.0f)];
}

- (void)setLoopAMs:(int32_t)val {
    auto st = Engine().snapshot();
    int32_t maxDur = st.durationMs > 1000 ? st.durationMs : 240000;
    int32_t clamped = std::clamp<int32_t>(val, 0, std::max<int32_t>(0, maxDur - 1000));
    Engine().config.loopAMs.store(clamped);
    int32_t bMs = Engine().config.loopBMs.load();
    if (bMs > 0 && bMs < clamped + 1000) {
        Engine().config.loopBMs.store(std::min<int32_t>(maxDur, clamped + 5000));
    }
    [self syncControlsFromEngine];
}

- (void)setLoopBMs:(int32_t)val {
    auto st = Engine().snapshot();
    int32_t maxDur = st.durationMs > 1000 ? st.durationMs : 240000;
    int32_t aMs = Engine().config.loopAMs.load();
    if (val >= maxDur - 200) {
        Engine().config.loopBMs.store(0);
    } else {
        int32_t clamped = std::clamp<int32_t>(val, aMs + 1000, maxDur);
        Engine().config.loopBMs.store(clamped);
    }
    [self syncControlsFromEngine];
}

- (void)onLoopASliderChanged:(UISlider*)slider {
    [self setLoopAMs:static_cast<int32_t>(slider.value)];
}

- (void)onLoopBSliderChanged:(UISlider*)slider {
    [self setLoopBMs:static_cast<int32_t>(slider.value)];
}

- (void)onLoopAButton:(UIButton*)btn {
    if (btn.tag == 999999) {
        auto st = Engine().snapshot();
        if (st.inSong && st.chartTimeMs >= 0) {
            [self setLoopAMs:st.chartTimeMs];
        }
        return;
    }
    [self setLoopAMs:Engine().config.loopAMs.load() + static_cast<int32_t>(btn.tag)];
}

- (void)onLoopBButton:(UIButton*)btn {
    auto st = Engine().snapshot();
    int32_t maxDur = st.durationMs > 1000 ? st.durationMs : 240000;
    if (btn.tag == 999999) {
        if (st.inSong && st.chartTimeMs >= 0) {
            [self setLoopBMs:st.chartTimeMs];
        }
        return;
    }
    int32_t cur = Engine().config.loopBMs.load();
    if (cur <= 0) cur = maxDur;
    [self setLoopBMs:cur + static_cast<int32_t>(btn.tag)];
}

- (void)onClearLoopTapped {
    Engine().config.loopAMs.store(0);
    Engine().config.loopBMs.store(0);
    Engine().config.loopEnabled.store(false);
    [self syncControlsFromEngine];
}

- (void)onRestartTapped {
    self.pausedByPanel = NO;
    [self closePanel];
    Engine().pendingRetry.store(true);
}

- (void)onPillDragged:(UIPanGestureRecognizer*)gr {
    UIView* view = gr.view;
    if (!view || !self.containerView) return;
    CGPoint delta = [gr translationInView:self.containerView];
    view.transform = CGAffineTransformTranslate(view.transform, delta.x, delta.y);
    [gr setTranslation:CGPointZero inView:self.containerView];
}

- (void)refreshUI {
    if (!self.pillButton) return;
    auto st = Engine().snapshot();
    const bool enabled = Engine().config.enabled.load();
    const float spd = Engine().config.speed.load();

    if (st.inSong) {
        NSString* title = nil;
        if (st.leadInActive) {
            title = [NSString stringWithFormat:@"READY %.1fs", st.leadInRemainingMs / 1000.0f];
        } else if (!enabled) {
            title = [NSString stringWithFormat:@"OFF %@", FormatMs(st.chartTimeMs)];
        } else if (Engine().config.loopEnabled.load()) {
            title = [NSString stringWithFormat:@"%.2fx A-B #%u %@", spd, st.rounds + 1, FormatMs(st.chartTimeMs)];
        } else {
            title = [NSString stringWithFormat:@"%.2fx %@", spd, FormatMs(st.chartTimeMs)];
        }
        [self.pillButton setTitle:title forState:UIControlStateNormal];
    } else if (!gVtableHooksInstalled.load(std::memory_order_relaxed)) {
        [self.pillButton setTitle:@"PRACTICE (NO HOOK)" forState:UIControlStateNormal];
    } else if (enabled) {
        [self.pillButton setTitle:[NSString stringWithFormat:@"PRACTICE %.2fx", spd] forState:UIControlStateNormal];
    } else {
        [self.pillButton setTitle:@"PRACTICE OFF" forState:UIControlStateNormal];
    }

    if (self.panelVisible && self.headerStatusLabel) {
        if (st.inSong) {
            self.headerStatusLabel.text = [NSString stringWithFormat:@"谱面 %@ / %@  循环#%u  FMOD=%d",
                                           FormatMs(st.chartTimeMs), FormatMs(st.durationMs),
                                           st.rounds, st.lastFmodError];
        } else {
            self.headerStatusLabel.text = @"当前在选曲/主界面 (设置自动保存)";
        }
    }
}

@end

// ============================================================================
// Crash diagnostics & constructor entry
// ============================================================================
@interface NSException (ArcPracticeProbeTrace)
- (instancetype)initWithName_arcProbe:(NSExceptionName)aName
                               reason:(NSString*)aReason
                             userInfo:(NSDictionary*)aUserInfo;
@end

@implementation NSException (ArcPracticeProbeTrace)

- (instancetype)initWithName_arcProbe:(NSExceptionName)aName
                               reason:(NSString*)aReason
                             userInfo:(NSDictionary*)aUserInfo {
    id result = [self initWithName_arcProbe:aName reason:aReason userInfo:aUserInfo];
    static thread_local bool sInHook = false;
    if (!sInHook && gExcLogCount.fetch_add(1, std::memory_order_relaxed) < 8) {
        sInHook = true;
        AppendProbeLog([NSString stringWithFormat:
            @"[NSException init] name=%@ reason=%@", aName, aReason]);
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
}

__attribute__((constructor))
static void ArcPracticePluginEntry() {
    @autoreleasepool {
        InitProbeLogPathCache();
        AppendProbeLog(@"=== ArcPractice Phase-1 plugin constructor entered ===");
        LoadPersistedConfig();
        InstallCrashDiagnostics();
        InstallVtableHooks();

        [[NSNotificationCenter defaultCenter]
            addObserverForName:UIApplicationDidBecomeActiveNotification
                        object:nil
                         queue:[NSOperationQueue mainQueue]
                    usingBlock:^(__unused NSNotification* note) {
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.8 * NSEC_PER_SEC)),
                           dispatch_get_main_queue(), ^{
                [[ArcPracticePanelController shared] attachIfNeeded];
            });
        }];
    }
}
