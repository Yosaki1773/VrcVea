#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

extern "C" {
void UnitySendMessage(const char *obj, const char *method, const char *msg);
UIViewController *UnityGetGLViewController(void);
}

@interface ArcPracticeDocumentPickerDelegate : NSObject <UIDocumentPickerDelegate>
@property (nonatomic, copy) NSString *callbackObject;
@property (nonatomic, copy) NSString *callbackMethod;
@property (nonatomic, assign) BOOL isFolderMode;
@end

static ArcPracticeDocumentPickerDelegate *gActivePickerDelegate = nil;

@implementation ArcPracticeDocumentPickerDelegate

- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls {
    NSURL *picked = urls.firstObject;
    if (picked == nil) {
        [self emitResult:@""];
        return;
    }

    BOOL accessed = [picked startAccessingSecurityScopedResource];
    NSString *resultPath = picked.path ?: @"";

    if (self.isFolderMode) {
        // Stage picked folder inside app temporary directory so C# Directory/File APIs can import safely
        NSFileManager *fm = [NSFileManager defaultManager];
        NSString *stageRoot = [NSTemporaryDirectory() stringByAppendingPathComponent:
            [NSString stringWithFormat:@"ArcPracticeFolderImport_%@", [[NSUUID UUID] UUIDString]]];
        NSString *destDir = [stageRoot stringByAppendingPathComponent:(picked.lastPathComponent ?: @"Pack")];
        NSError *err = nil;
        [fm createDirectoryAtPath:stageRoot withIntermediateDirectories:YES attributes:nil error:&err];
        if (err == nil && [fm copyItemAtURL:picked toURL:[NSURL fileURLWithPath:destDir] error:&err]) {
            resultPath = destDir;
        }
    }

    if (accessed) {
        [picked stopAccessingSecurityScopedResource];
    }

    [self emitResult:resultPath];
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller {
    [self emitResult:@""];
}

- (void)emitResult:(NSString *)path {
    if (self.callbackObject.length > 0 && self.callbackMethod.length > 0) {
        UnitySendMessage(self.callbackObject.UTF8String, self.callbackMethod.UTF8String, (path ?: @"").UTF8String);
    }
    gActivePickerDelegate = nil;
}

@end

static void PresentPicker(NSArray<UTType *> *types, BOOL asCopy, BOOL isFolderMode, const char *cbObj, const char *cbMethod) {
    NSString *objStr = cbObj ? [NSString stringWithUTF8String:cbObj] : @"";
    NSString *methodStr = cbMethod ? [NSString stringWithUTF8String:cbMethod] : @"";

    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *rootVc = UnityGetGLViewController();
        if (rootVc == nil) {
            UnitySendMessage(objStr.UTF8String, methodStr.UTF8String, "");
            return;
        }

        UIDocumentPickerViewController *picker = [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:types asCopy:asCopy];
        picker.allowsMultipleSelection = NO;
        picker.modalPresentationStyle = UIModalPresentationFormSheet;

        ArcPracticeDocumentPickerDelegate *delegate = [[ArcPracticeDocumentPickerDelegate alloc] init];
        delegate.callbackObject = objStr;
        delegate.callbackMethod = methodStr;
        delegate.isFolderMode = isFolderMode;
        gActivePickerDelegate = delegate;
        picker.delegate = delegate;

        [rootVc presentViewController:picker animated:YES completion:nil];
    });
}

#define ARC_IOS_EXPORT __attribute__((visibility("default")))

extern "C" {

// Strictly separated ZIP picker (never mixes UTTypeZIP and UTTypeFolder!)
ARC_IOS_EXPORT void arc_ios_pick_zip_file(const char *callbackObject, const char *callbackMethod) {
    NSArray<UTType *> *types = @[UTTypeZIP, UTTypeArchive];
    PresentPicker(types, YES, NO, callbackObject, callbackMethod);
}

// Strictly separated Folder picker
ARC_IOS_EXPORT void arc_ios_pick_folder(const char *callbackObject, const char *callbackMethod) {
    NSArray<UTType *> *types = @[UTTypeFolder];
    PresentPicker(types, NO, YES, callbackObject, callbackMethod);
}

// Image picker for 403x717 pack cover upload
ARC_IOS_EXPORT void arc_ios_pick_image_file(const char *callbackObject, const char *callbackMethod) {
    NSArray<UTType *> *types = @[UTTypeImage];
    PresentPicker(types, YES, NO, callbackObject, callbackMethod);
}

ARC_IOS_EXPORT void arc_ios_copy_to_clipboard(const char *utf8Text) {
    if (!utf8Text) return;
    NSString *str = [NSString stringWithUTF8String:utf8Text];
    dispatch_async(dispatch_get_main_queue(), ^{
        [UIPasteboard generalPasteboard].string = str ?: @"";
    });
}

}
