#import <AppKit/AppKit.h>
#import <CoreGraphics/CoreGraphics.h>

// All functions run on the Cocoa main thread. A local event monitor only receives
// events already delivered to this Rhino process. It exists only during a session.
static __weak NSWindow *window;
static id monitor;
static NSMutableArray *observers;
static BOOL active, cursorHidden, wantsExit, mouseMovesBefore;
static NSInteger held, pressed;
static int pauseReason;
static double dx, dy;

static void suspendInput(int reason) {
    if (active) pauseReason = reason;
    if (active) {
        CGAssociateMouseAndMouseCursorPosition(true);
        window.acceptsMouseMovedEvents = mouseMovesBefore;
    }
    if (cursorHidden) [NSCursor unhide];
    cursorHidden = active = NO;
    held = pressed = 0;
    dx = dy = 0;
}

void linecs_input_end(void) {
    suspendInput(0);
    if (monitor) [NSEvent removeMonitor:monitor];
    monitor = nil;
    for (id o in observers) [[NSNotificationCenter defaultCenter] removeObserver:o];
    observers = nil;
    window = nil;
    wantsExit = NO;
}

static unsigned button(unsigned short key) {
    switch (key) {
        case 13: return 1;  // W
        case 1:  return 2;  // S
        case 0:  return 4;  // A
        case 2:  return 8;  // D
        case 49: return 32; // Space
        case 8:  return 64; // C
        case 14: return 128;// E
        default: return 0;
    }
}

static int focusLoss(void) {
    if (!NSApp.isActive) return 1;
    if (NSApp.modalWindow || window.attachedSheet) return 2;
    if (!window || NSApp.keyWindow != window) return 3;
    return 0;
}

static NSEvent *handle(NSEvent *e) {
    if (!active) return e;
    int reason = focusLoss();
    if (reason) { suspendInput(reason); return e; }
    // Non-activating panels can receive clicks and button releases even while
    // the document stays key. A release routed there must clear our held state.
    if (e.window && e.window != window) {
        if (e.type != NSEventTypeMouseMoved) suspendInput(6);
        return e;
    }
    if ((e.modifierFlags & NSEventModifierFlagCommand) && e.type == NSEventTypeKeyDown) {
        suspendInput(5);
        return e;
    }
    if (e.type == NSEventTypeKeyDown || e.type == NSEventTypeKeyUp) {
        if (e.keyCode == 53) {
            wantsExit = YES;
            suspendInput(0);
            return nil;
        }
        unsigned bit = button(e.keyCode);
        if (bit && e.type == NSEventTypeKeyDown) {
            if (!e.isARepeat) pressed |= bit;
            held |= bit;
        } else if (bit) held &= ~bit;
        return nil;
    }
    if (e.type == NSEventTypeLeftMouseDown) { pressed |= 16; held |= 16; }
    if (e.type == NSEventTypeLeftMouseUp) held &= ~16;
    if (e.type == NSEventTypeMouseMoved || e.type == NSEventTypeLeftMouseDragged ||
        e.type == NSEventTypeRightMouseDragged || e.type == NSEventTypeOtherMouseDragged) {
        dx += e.deltaX;
        dy += e.deltaY;
    }
    return nil;
}

int linecs_input_begin(void *documentHandle) {
    if (!NSThread.isMainThread) return -1;
    linecs_input_end();
    id candidate = (__bridge id)documentHandle;
    if ([candidate isKindOfClass:NSWindow.class]) window = candidate;
    else if ([candidate isKindOfClass:NSView.class]) window = [(NSView *)candidate window];
    if (!window) return -6;
    if (!NSApp.isActive) return -2;
    if (!NSApp.keyWindow) return -3;
    if (NSApp.modalWindow || window.attachedSheet) return -4;
    if (NSApp.keyWindow != window) return -5;
    pauseReason = 0;
    CGError err = CGAssociateMouseAndMouseCursorPosition(false);
    if (err != kCGErrorSuccess) return -(10000 + (int)err);
    active = YES;
    mouseMovesBefore = window.acceptsMouseMovedEvents;
    window.acceptsMouseMovedEvents = YES;
    [NSCursor hide];
    cursorHidden = YES;
    NSEventMask mask = NSEventMaskKeyDown | NSEventMaskKeyUp | NSEventMaskMouseMoved |
        NSEventMaskLeftMouseDown | NSEventMaskLeftMouseUp | NSEventMaskLeftMouseDragged |
        NSEventMaskRightMouseDown | NSEventMaskRightMouseUp | NSEventMaskRightMouseDragged |
        NSEventMaskOtherMouseDown | NSEventMaskOtherMouseUp | NSEventMaskOtherMouseDragged |
        NSEventMaskScrollWheel;
    monitor = [NSEvent addLocalMonitorForEventsMatchingMask:mask handler:^NSEvent *(NSEvent *e) {
        return handle(e);
    }];
    observers = [NSMutableArray array];
    NSNotificationCenter *nc = NSNotificationCenter.defaultCenter;
    for (NSString *name in @[NSApplicationWillResignActiveNotification, NSWindowDidResignKeyNotification,
                             NSMenuDidBeginTrackingNotification, NSWindowWillBeginSheetNotification]) {
        id observed = ([name isEqual:NSWindowDidResignKeyNotification] ||
                       [name isEqual:NSWindowWillBeginSheetNotification]) ? window : nil;
        [observers addObject:[nc addObserverForName:name object:observed queue:nil
                                        usingBlock:^(NSNotification *n) {
            int reason = [n.name isEqual:NSMenuDidBeginTrackingNotification] ? 4 :
                         [n.name isEqual:NSApplicationWillResignActiveNotification] ? 1 :
                         [n.name isEqual:NSWindowWillBeginSheetNotification] ? 2 : 3;
            suspendInput(reason);
        }]];
    }
    if (!monitor) { linecs_input_end(); return 0; }
    return 1;
}

int linecs_input_status(void) {
    int reason = active ? focusLoss() : 0;
    if (reason) suspendInput(reason);
    return wantsExit ? -1 : active ? 1 : 0;
}

int linecs_input_pause_reason(void) { return pauseReason; }

void linecs_input_read(int *buttons, double *yaw, double *pitch) {
    *buttons = (int)(held | pressed);
    *yaw = dx;
    *pitch = dy;
    pressed = 0;
    dx = dy = 0;
}
