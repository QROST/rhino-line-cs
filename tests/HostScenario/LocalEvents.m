#import <AppKit/AppKit.h>
#import <CoreGraphics/CoreGraphics.h>

static NSPanel *testPanel;
static __weak NSWindow *documentWindow;
static id panelMonitor;
static int delivered;

// Only the dedicated Rhino process receives these events. The transparent test
// panel is ordered behind the document without ever becoming key or main.
int linecs_test_panel_begin(void) {
    documentWindow = NSApp.keyWindow;
    if (!documentWindow || testPanel) return 0;
    testPanel = [[NSPanel alloc] initWithContentRect:NSMakeRect(0, 0, 8, 8)
        styleMask:NSWindowStyleMaskBorderless | NSWindowStyleMaskNonactivatingPanel
        backing:NSBackingStoreBuffered defer:NO];
    testPanel.releasedWhenClosed = NO;
    testPanel.alphaValue = 0;
    testPanel.acceptsMouseMovedEvents = YES;
    [testPanel orderBack:nil];
    panelMonitor = [NSEvent addLocalMonitorForEventsMatchingMask:
        NSEventMaskMouseMoved | NSEventMaskLeftMouseDragged | NSEventMaskLeftMouseDown | NSEventMaskLeftMouseUp
        handler:^NSEvent *(NSEvent *event) {
            if (event.window == testPanel && event.eventNumber == 8172) {
                switch (event.type) {
                    case NSEventTypeMouseMoved: delivered |= 1; break;
                    case NSEventTypeLeftMouseDragged: delivered |= 2; break;
                    case NSEventTypeLeftMouseDown: delivered |= 4; break;
                    case NSEventTypeLeftMouseUp: delivered |= 8; break;
                    default: break;
                }
            }
            return event;
        }];
    delivered = 0;
    return panelMonitor && NSApp.keyWindow == documentWindow && testPanel.windowNumber > 0;
}

int linecs_test_panel_status(void) {
    return documentWindow && NSApp.keyWindow == documentWindow && documentWindow != testPanel ? delivered : -1;
}

void linecs_test_panel_end(void) {
    if (panelMonitor) [NSEvent removeMonitor:panelMonitor];
    panelMonitor = nil;
    [testPanel orderOut:nil];
    [testPanel close];
    testPanel = nil;
    documentWindow = nil;
}

// In-process test fixture; never injects OS-wide events. Not included in package.
void linecs_test_event(int kind, int a, int b) {
    NSWindow *w = NSApp.keyWindow;
    NSEvent *e = nil;
    switch (kind) {
        case 0:
        case 1:
            e = [NSEvent keyEventWithType:(kind ? NSEventTypeKeyUp : NSEventTypeKeyDown)
                  location:NSZeroPoint modifierFlags:0 timestamp:NSProcessInfo.processInfo.systemUptime
                  windowNumber:w.windowNumber context:nil characters:@"" charactersIgnoringModifiers:@""
                  isARepeat:NO keyCode:(unsigned short)a];
            break;
        case 2: {
            CGEventRef event = CGEventCreateMouseEvent(NULL, kCGEventMouseMoved, CGPointZero, kCGMouseButtonLeft);
            CGEventSetIntegerValueField(event, kCGMouseEventDeltaX, a);
            CGEventSetIntegerValueField(event, kCGMouseEventDeltaY, b);
            e = [NSEvent eventWithCGEvent:event];
            CFRelease(event);
            break;
        }
        case 3:
        case 4:
            e = [NSEvent mouseEventWithType:(kind == 3 ? NSEventTypeLeftMouseDown : NSEventTypeLeftMouseUp)
                 location:NSZeroPoint modifierFlags:0 timestamp:NSProcessInfo.processInfo.systemUptime
                 windowNumber:w.windowNumber context:nil eventNumber:1 clickCount:1 pressure:1];
            break;
        case 5:
            [NSNotificationCenter.defaultCenter postNotificationName:NSMenuDidBeginTrackingNotification object:nil];
            return;
        case 6:
            [NSNotificationCenter.defaultCenter postNotificationName:NSWindowDidResignKeyNotification object:w];
            return;
        case 7:
            [NSApp activateIgnoringOtherApps:YES];
            [NSApp.mainWindow makeKeyAndOrderFront:nil];
            return;
        case 8: case 9: case 10: case 11: {
            NSEventType types[] = { NSEventTypeMouseMoved, NSEventTypeLeftMouseDragged,
                                    NSEventTypeLeftMouseDown, NSEventTypeLeftMouseUp };
            if (!testPanel) return;
            e = [NSEvent mouseEventWithType:types[kind - 8] location:NSMakePoint(2, 2)
                modifierFlags:0 timestamp:NSProcessInfo.processInfo.systemUptime
                windowNumber:testPanel.windowNumber context:nil eventNumber:8172 clickCount:1 pressure:0];
            break;
        }
    }
    if (e) [NSApp postEvent:e atStart:NO];
}

const char *linecs_test_window_info(void) {
    NSWindow *w = NSApp.keyWindow, *m = NSApp.modalWindow, *sheet = w.attachedSheet;
    static NSString *answer;
    answer = [NSString stringWithFormat:@"active=%d; key=%@; modal=%@/%@; sheet=%@/%@; keyIsModal=%d", NSApp.isActive, NSStringFromClass(w.class), NSStringFromClass(m.class), m.title, NSStringFromClass(sheet.class), sheet.title, w==m];
    return answer.UTF8String;
}

// Standard red close-button action, guarded by the exact runner-owned NSDocument.
int linecs_test_close_fixture(void *handle, const char *path) {
    if (!handle || !path || !NSThread.isMainThread) return 0;
    id object = (__bridge id)handle;
    NSWindow *window = [object isKindOfClass:NSView.class] ? [(NSView *)object window] : object;
    if (![window isKindOfClass:NSWindow.class] || !window || NSApp.keyWindow != window ||
        window.attachedSheet || NSApp.modalWindow) return -1;
    NSDocument *document = [NSDocumentController.sharedDocumentController documentForWindow:window];
    NSString *expected = [NSString stringWithUTF8String:path].stringByResolvingSymlinksInPath;
    if (!document || document.isDocumentEdited || ![document.fileURL.path.stringByResolvingSymlinksInPath
        isEqualToString:expected]) return -2;
    [window performClose:nil];
    return 1;
}
