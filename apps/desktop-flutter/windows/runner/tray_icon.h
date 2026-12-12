#ifndef RUNNER_TRAY_ICON_H_
#define RUNNER_TRAY_ICON_H_

#include <windows.h>

// Tray icon plus close interception.
//
// Closing the window does not exit: WM_CLOSE only hides it, the tray icon
// stays alive, and the tray menu's Quit item is the only way to end the
// process (it also removes the icon).
class TrayIcon {
 public:
  // Register the tray icon once, after the window exists.
  static void Install(HWND window);

  // Called from the window procedure. Returns true when the message was
  // handled and writes the result into |result|.
  static bool HandleMessage(HWND window,
                            UINT message,
                            WPARAM wparam,
                            LPARAM lparam,
                            LRESULT* result);

  // Remove the tray icon (call before destroying the window).
  static void Remove();

  // Whether the window is currently hidden into the tray.
  static bool hidden();

 private:
  static void ShowWindowFromTray(HWND window);
  static void ShowMenu(HWND window);
};

#endif  // RUNNER_TRAY_ICON_H_