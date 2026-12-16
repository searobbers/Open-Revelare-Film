#import <AppKit/AppKit.h>

using PickCompletion = void (*)(void* context, const char* pathsJson);

extern "C" __attribute__((visibility("default")))
void orwm_pick_import_sources(void* owner, int ownerIsView, const char* title, void* context, PickCompletion complete)
{
    @autoreleasepool {
        if (!NSThread.isMainThread || owner == nullptr) {
            complete(context, nullptr);
            return;
        }

        NSWindow* window = ownerIsView ? ((__bridge NSView*)owner).window : (__bridge NSWindow*)owner;
        if (window == nil) {
            complete(context, nullptr);
            return;
        }

        NSOpenPanel* panel = [NSOpenPanel openPanel];
        panel.title = [NSString stringWithUTF8String:title];
        panel.canChooseFiles = YES;
        panel.canChooseDirectories = YES;
        panel.allowsMultipleSelection = YES;
        [panel beginSheetModalForWindow:window completionHandler:^(NSModalResponse response) {
            NSMutableArray<NSString*>* paths = [NSMutableArray array];
            if (response == NSModalResponseOK) {
                for (NSURL* url in panel.URLs) {
                    NSString* path = url.path;
                    if (url.isFileURL && path != nil) [paths addObject:path];
                }
            }
            NSData* data = [NSJSONSerialization dataWithJSONObject:paths options:0 error:nil];
            NSString* json = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
            complete(context, json.UTF8String);
        }];
    }
}
