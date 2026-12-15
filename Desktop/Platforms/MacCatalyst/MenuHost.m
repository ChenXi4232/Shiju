// The AppKit process is only alive while its Catalyst parent holds stdin open.
// The channel has a closed set of commands. It never executes shell input.
#import <Cocoa/Cocoa.h>
#import <Carbon/Carbon.h>
#import <ApplicationServices/ApplicationServices.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

static const OSType ShijuSignature = 0x534A4D55;
static const UInt32 KeyCodes[] = {
    kVK_ANSI_A, kVK_ANSI_B, kVK_ANSI_C, kVK_ANSI_D, kVK_ANSI_E,
    kVK_ANSI_F, kVK_ANSI_G, kVK_ANSI_H, kVK_ANSI_I, kVK_ANSI_J,
    kVK_ANSI_K, kVK_ANSI_L, kVK_ANSI_M, kVK_ANSI_N, kVK_ANSI_O,
    kVK_ANSI_P, kVK_ANSI_Q, kVK_ANSI_R, kVK_ANSI_S, kVK_ANSI_T,
    kVK_ANSI_U, kVK_ANSI_V, kVK_ANSI_W, kVK_ANSI_X, kVK_ANSI_Y, kVK_ANSI_Z
};

static id ReadAttribute(AXUIElementRef element, CFStringRef attribute) {
    CFTypeRef result = NULL;
    if (AXUIElementCopyAttributeValue(element, attribute, &result) != kAXErrorSuccess) return nil;
    return CFBridgingRelease(result);
}

static BOOL IsAntigravityApplication(NSString *identifier, NSString *executable) {
    return [identifier.lowercaseString isEqualToString:@"com.google.antigravity"] ||
           [identifier.lowercaseString isEqualToString:@"com.google.antigravity-ide"] ||
           [executable.lowercaseString isEqualToString:@"antigravity"] ||
           [executable.lowercaseString isEqualToString:@"antigravity ide"];
}

static BOOL IsTerminal(AXUIElementRef element) {
    id classes = ReadAttribute(element, CFSTR("AXDOMClassList"));
    if (![classes isKindOfClass:NSArray.class]) return NO;
    for (id name in classes) {
        if ([name isKindOfClass:NSString.class] && [name localizedCaseInsensitiveContainsString:@"xterm"])
            return YES;
    }
    return NO;
}

static NSString *SelectedText(pid_t pid, BOOL antigravity) {
    AXUIElementRef app = AXUIElementCreateApplication(pid);
    if (!app) return @"";
    AXUIElementSetMessagingTimeout(app, 0.15f);
    id focus = ReadAttribute(app, kAXFocusedUIElementAttribute);
    CFRelease(app);
    NSString *selected = @"";
    // Some clients expose selection on the document containing the focused view.
    for (int n = 0; focus && n < 4; n++) {
        if (CFGetTypeID((__bridge CFTypeRef)focus) != AXUIElementGetTypeID()) break;
        AXUIElementRef element = (__bridge AXUIElementRef)focus;
        AXUIElementSetMessagingTimeout(element, 0.12f);
        pid_t owner = 0;
        if (AXUIElementGetPid(element, &owner) != kAXErrorSuccess || owner != pid) break;
        if ([ReadAttribute(element, kAXSubroleAttribute) isEqual:(__bridge NSString *)kAXSecureTextFieldSubrole])
            return @"";
        if (antigravity && IsTerminal(element)) return @"";
        if (selected.length == 0) {
            id text = ReadAttribute(element, kAXSelectedTextAttribute);
            if ([text isKindOfClass:NSString.class] && [text length] > 0) {
                if ([text length] > 250000) return @"";
                if (!antigravity) return text;
                selected = text;
            }
        }
        focus = ReadAttribute(element, kAXParentAttribute);
    }
    return selected;
}

static void CaptureSelection(void) {
    NSRunningApplication *front = NSWorkspace.sharedWorkspace.frontmostApplication;
    NSString *identifier = front.bundleIdentifier.lowercaseString;
    NSString *executable = front.executableURL.lastPathComponent;
    BOOL codex = [identifier isEqualToString:@"com.openai.codex"] || [executable isEqualToString:@"Codex"];
    BOOL chat = [identifier isEqualToString:@"com.openai.chat"] || [executable isEqualToString:@"ChatGPT"];
    BOOL antigravity = IsAntigravityApplication(identifier, executable);
    BOOL trusted = AXIsProcessTrusted();
    NSString *text = @"";
    // Never access the clipboard. A missing or unsupported selection stays empty.
    if (trusted && (codex || chat || antigravity) && front.processIdentifier > 0) {
        text = SelectedText(front.processIdentifier, antigravity);
        if (front.processIdentifier != NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier)
            text = @"";
    }
    NSString *encoded = [[text dataUsingEncoding:NSUTF8StringEncoding] base64EncodedStringWithOptions:0];
    printf("capture %d %d %s\n", antigravity ? 2 : codex ? 1 : 0, trusted ? 1 : 0, encoded.UTF8String);
}

@interface SJMenu : NSObject <NSApplicationDelegate>
@property(nonatomic, strong) NSStatusItem *status;
@property(nonatomic, strong) NSRunningApplication *parent;
@property(nonatomic, assign) EventHandlerRef handler;
@property(nonatomic, assign) EventHotKeyRef hotkey;
@property(nonatomic, assign) UInt32 current;
@property(nonatomic, assign) UInt32 modifiers;
@property(nonatomic, assign) int letter;
@property(nonatomic, assign) BOOL pressed;
@end

static OSStatus HandleHotKey(EventHandlerCallRef next, EventRef event, void *context) {
    SJMenu *menu = (__bridge SJMenu *)context;
    EventHotKeyID key = {0};
    if (GetEventParameter(event, kEventParamDirectObject, typeEventHotKeyID, NULL,
                          sizeof(key), NULL, &key) != noErr ||
        key.signature != ShijuSignature || key.id != menu.current) return eventNotHandledErr;
    if (GetEventKind(event) == kEventHotKeyReleased) menu.pressed = NO;
    else if (!menu.pressed) {
        menu.pressed = YES;
        CaptureSelection();
    }
    return noErr;
}

@implementation SJMenu
- (BOOL)bind:(unsigned int)number flags:(unsigned int)flags letter:(int)letter {
    if (!_handler || !number || letter < 'A' || letter > 'Z' || !(flags & 3) || (flags & ~7)) return NO;
    if (_hotkey && _modifiers == flags && _letter == letter) return YES;
    UInt32 modifiers = ((flags & 1) ? controlKey : 0) |
                       ((flags & 2) ? optionKey : 0) |
                       ((flags & 4) ? shiftKey : 0);
    EventHotKeyID identifier = { ShijuSignature, number };
    EventHotKeyRef candidate = NULL;
    if (RegisterEventHotKey(KeyCodes[letter - 'A'], modifiers, identifier,
                            GetApplicationEventTarget(), 0, &candidate) != noErr) return NO;
    if (_hotkey) UnregisterEventHotKey(_hotkey);
    _hotkey = candidate;
    _current = number;
    _modifiers = flags;
    _letter = letter;
    _pressed = NO;
    return YES;
}
- (void)clicked:(NSMenuItem *)sender {
    switch (sender.tag) {
        case 1: puts("show"); break;
        case 2: puts("paste"); break;
        case 3: puts("settings"); break;
        case 4: puts("quit"); break;
        case 6: [_parent hide]; break;
        case 5: {
            NSDictionary *options = @{(__bridge NSString *)kAXTrustedCheckOptionPrompt: @YES};
            BOOL trusted = AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef)options);
            printf("access %d\n", trusted ? 1 : 0);
            break;
        }
    }
}
- (void)add:(NSString *)title to:(NSMenu *)menu tag:(NSInteger)tag {
    NSMenuItem *item = [menu addItemWithTitle:title action:@selector(clicked:) keyEquivalent:@""];
    item.tag = tag;
    item.target = self;
}
- (void)receive:(NSString *)message {
    if (!message || !_parent || _parent.terminated || [message isEqualToString:@"stop"]) {
        [NSApp terminate:nil];
        return;
    }
    if ([message isEqualToString:@"show"]) {
        [_parent unhide];
        if (@available(macOS 14.0, *)) {
            [NSApp activate];
            [NSApp yieldActivationToApplication:_parent];
            [_parent activateWithOptions:NSApplicationActivateAllWindows];
        } else {
            [_parent activateWithOptions:NSApplicationActivateAllWindows | NSApplicationActivateIgnoringOtherApps];
        }
    } else if ([message isEqualToString:@"hide"]) {
        [_parent hide];
    } else {
        unsigned int number = 0, flags = 0;
        int letter = 0;
        if (sscanf(message.UTF8String, "bind %u %u %d", &number, &flags, &letter) == 3)
            printf("bound %u %d\n", number, [self bind:number flags:flags letter:letter] ? 1 : 0);
    }
}
- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    _parent = [NSRunningApplication runningApplicationWithProcessIdentifier:getppid()];
    if (!_parent || ![_parent.bundleIdentifier isEqualToString:@"org.shiju.desktop"]) {
        [NSApp terminate:nil];
        return;
    }
    _status = [NSStatusBar.systemStatusBar statusItemWithLength:NSVariableStatusItemLength];
    _status.button.title = @"拾句";
    NSMenu *menu = [[NSMenu alloc] initWithTitle:@"拾句"];
    [self add:@"打开拾句" to:menu tag:1];
    [self add:@"隐藏拾句" to:menu tag:6];
    [self add:@"从剪贴板摘录" to:menu tag:2];
    [self add:@"设置…" to:menu tag:3];
    [self add:@"允许读取选区…" to:menu tag:5];
    [menu addItem:NSMenuItem.separatorItem];
    [self add:@"退出拾句" to:menu tag:4];
    _status.menu = menu;
    EventTypeSpec kinds[] = {{kEventClassKeyboard, kEventHotKeyPressed},
                             {kEventClassKeyboard, kEventHotKeyReleased}};
    InstallApplicationEventHandler(HandleHotKey, 2, kinds, (__bridge void *)self, &_handler);
    printf("ready %d %d\n", _status.button != nil ? 1 : 0, AXIsProcessTrusted() ? 1 : 0);
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
        char line[128];
        while (fgets(line, sizeof(line), stdin)) {
            @autoreleasepool {
                line[strcspn(line, "\r\n")] = 0;
                NSString *message = [NSString stringWithUTF8String:line];
                dispatch_async(dispatch_get_main_queue(), ^{ [self receive:message]; });
            }
        }
        dispatch_async(dispatch_get_main_queue(), ^{ [NSApp terminate:nil]; });
    });
}
- (void)applicationWillTerminate:(NSNotification *)notification {
    if (_hotkey) UnregisterEventHotKey(_hotkey);
    if (_handler) RemoveEventHandler(_handler);
    if (_status) [NSStatusBar.systemStatusBar removeStatusItem:_status];
}
@end

int main(void) {
    @autoreleasepool {
        signal(SIGPIPE, SIG_IGN);
        setvbuf(stdout, NULL, _IOLBF, 0);
        NSApplication *app = [NSApplication sharedApplication];
        [app setActivationPolicy:NSApplicationActivationPolicyAccessory];
        __attribute__((objc_precise_lifetime)) SJMenu *host = [SJMenu new];
        app.delegate = host;
        [app run];
    }
    return 0;
}
