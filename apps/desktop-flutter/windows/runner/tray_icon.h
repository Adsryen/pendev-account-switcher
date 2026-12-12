#ifndef RUNNER_TRAY_ICON_H_
#define RUNNER_TRAY_ICON_H_

#include <windows.h>

#include <functional>
#include <string>
#include <vector>

// Tray icon plus close interception.
//
// Closing the window does not exit: WM_CLOSE only hides it, the tray icon
// stays alive, and the tray menu's Quit item is the only way to end the
// process (it also removes the icon).
//
// The tray content (tooltip text and account list) is pushed from Dart through
// the "pen_accounts/tray" method channel, so the menu always mirrors the live
// account state.
class TrayIcon {
 public:
  struct AccountItem {
    std::wstring id;
    std::wstring label;
    bool active = false;
  };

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

  // Refresh tooltip and the account list shown in the context menu.
  static void UpdateContent(const std::wstring& tooltip,
                            const std::vector<AccountItem>& accounts);

  // Called with the account id when the user picks an account from the menu.
  static void SetSwitchHandler(std::function<void(const std::wstring&)> handler);

  // Window handle used for native callbacks; empty when not installed.
  static HWND window();

 private:
  static void ShowWindowFromTray(HWND window);
  static void ShowMenu(HWND window);
};

#endif  // RUNNER_TRAY_ICON_H_