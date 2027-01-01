# macOS window management validation

The main workspace explicitly participates in Stage Manager as a primary window on macOS 13 and later, using the documented [AppKit collection behavior](https://developer.apple.com/documentation/appkit/nswindow/collectionbehavior-swift.struct/primary). Avalonia 12.2 initializes the native window with the older fullscreen-only primary behavior. Parley preserves the existing fullscreen, Spaces and window cycling flags and applies the Stage Manager role after the window has opened, so Avalonia's startup fullscreen handling remains unchanged. Secondary windows and macOS versions before 13 keep their normal platform behavior.

Use the built-in preview to test these scenarios without any real project or provider session:

1. Enable Stage Manager in macOS and open the preview.
2. Hover the green window button and place Parley in a fullscreen Split View with another application.
3. Switch to another Space, then back to the Split View. Repeat while Parley and the other application have focus respectively.
4. Verify the window is still accessible, its chat and menus accept input and the splitter can be dragged.
5. Return to a normal Space, switch between Stage Manager sets, and verify Parley stays in the appropriate set instead of following the active Space or appearing over another app.
6. Minimize Parley deliberately and confirm it remains minimized until explicitly restored; repeat with Stage Manager disabled and verify ordinary fullscreen, windows and menus still work.

The automated tests cover the collection behavior bit transformation; they do not emulate Apple's actual Stage Manager or Space transitions.
