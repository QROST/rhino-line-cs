#import <AppKit/AppKit.h>
#import <CoreGraphics/CoreGraphics.h>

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
    }
    if (e) [NSApp postEvent:e atStart:NO];
}

const char *linecs_test_window_info(void) {
    NSWindow *w = NSApp.keyWindow, *m = NSApp.modalWindow, *sheet = w.attachedSheet;
    static NSString *answer;
    answer = [NSString stringWithFormat:@"active=%d; key=%@; modal=%@/%@; sheet=%@/%@; keyIsModal=%d", NSApp.isActive, NSStringFromClass(w.class), NSStringFromClass(m.class), m.title, NSStringFromClass(sheet.class), sheet.title, w==m];
    return answer.UTF8String;
}
