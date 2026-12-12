#include "tray_icon.h"

#include <utility>

#include "resource.h"

namespace {

// Tray callback message; any value in the WM_APP range works.
constexpr UINT kTrayCallbackMessage = WM_APP + 1;
constexpr UINT kMenuShow = 40001;
constexpr UINT kMenuQuit = 40002;
// Account entries start here; index within the pushed list is added to it.
constexpr UINT kMenuAccountBase = 41000;

// Keep this translation unit ASCII-only: MSVC parses sources without a BOM
// using the local code page, and non-ASCII literals break the build there.
// Chinese text therefore uses \u escapes.
constexpr wchar_t kDefaultTooltip[] = L"Pen \u8D26\u53F7\u5207\u6362\u5668";
constexpr wchar_t kMenuShowText[] = L"\u663E\u793A\u4E3B\u7A97\u53E3";  // show main window
constexpr wchar_t kMenuQuitText[] = L"\u9000\u51FA";                    // quit
constexpr wchar_t kMenuHeaderText[] =
    L"\u5FEB\u901F\u5207\u6362\u8D26\u53F7";  // quick switch accounts

NOTIFYICONDATAW g_icon = {};
bool g_installed = false;
bool g_hidden = false;
std::wstring g_tooltip = kDefaultTooltip;
std::vector<TrayIcon::AccountItem> g_accounts;
std::function<void(const std::wstring&)> g_switch_handler;

void ApplyTooltip() {
  if (!g_installed) {
    return;
  }
  lstrcpynW(g_icon.szTip, g_tooltip.c_str(), ARRAYSIZE(g_icon.szTip));
  g_icon.uFlags = NIF_TIP;
  Shell_NotifyIconW(NIM_MODIFY, &g_icon);
  g_icon.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
}

}  // namespace

void TrayIcon::Install(HWND window) {
  if (g_installed) {
    return;
  }
  ZeroMemory(&g_icon, sizeof(g_icon));
  g_icon.cbSize = sizeof(NOTIFYICONDATAW);
  g_icon.hWnd = window;
  g_icon.uID = 1;
  g_icon.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
  g_icon.uCallbackMessage = kTrayCallbackMessage;
  g_icon.hIcon =
      static_cast<HICON>(LoadImageW(GetModuleHandleW(nullptr),
                                    MAKEINTRESOURCEW(IDI_APP_ICON),
                                    IMAGE_ICON, 16, 16, LR_DEFAULTCOLOR));
  if (g_icon.hIcon == nullptr) {
    g_icon.hIcon = LoadIconW(nullptr, IDI_APPLICATION);
  }
  lstrcpynW(g_icon.szTip, g_tooltip.c_str(), ARRAYSIZE(g_icon.szTip));
  g_installed = Shell_NotifyIconW(NIM_ADD, &g_icon) != FALSE;
}

void TrayIcon::Remove() {
  if (!g_installed) {
    return;
  }
  Shell_NotifyIconW(NIM_DELETE, &g_icon);
  if (g_icon.hIcon != nullptr) {
    DestroyIcon(g_icon.hIcon);
    g_icon.hIcon = nullptr;
  }
  g_installed = false;
  g_hidden = false;
}

bool TrayIcon::hidden() { return g_hidden; }

HWND TrayIcon::window() { return g_installed ? g_icon.hWnd : nullptr; }

void TrayIcon::UpdateContent(const std::wstring& tooltip,
                             const std::vector<AccountItem>& accounts) {
  g_tooltip = tooltip.empty() ? kDefaultTooltip : tooltip;
  g_accounts = accounts;
  ApplyTooltip();
}

void TrayIcon::SetSwitchHandler(
    std::function<void(const std::wstring&)> handler) {
  g_switch_handler = std::move(handler);
}

void TrayIcon::ShowWindowFromTray(HWND window) {
  ShowWindow(window, SW_SHOW);
  ShowWindow(window, SW_RESTORE);
  SetForegroundWindow(window);
  g_hidden = false;
}

void TrayIcon::ShowMenu(HWND window) {
  HMENU menu = CreatePopupMenu();
  if (menu == nullptr) {
    return;
  }
  AppendMenuW(menu, MF_STRING, kMenuShow, kMenuShowText);

  if (!g_accounts.empty()) {
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING | MF_DISABLED, 0, kMenuHeaderText);
    UINT index = 0;
    for (const AccountItem& item : g_accounts) {
      UINT flags = MF_STRING;
      if (item.active) {
        // Checked and disabled: the account already in use cannot be re-picked.
        flags |= MF_CHECKED | MF_GRAYED;
      }
      AppendMenuW(menu, flags, kMenuAccountBase + index, item.label.c_str());
      ++index;
    }
  }

  AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
  AppendMenuW(menu, MF_STRING, kMenuQuit, kMenuQuitText);

  POINT cursor = {};
  GetCursorPos(&cursor);
  // A tray menu must own the foreground, otherwise it will not dismiss.
  SetForegroundWindow(window);
  UINT command = TrackPopupMenu(menu,
                                TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
                                cursor.x, cursor.y, 0, window, nullptr);
  DestroyMenu(menu);

  if (command == kMenuShow) {
    ShowWindowFromTray(window);
  } else if (command == kMenuQuit) {
    Remove();
    DestroyWindow(window);
  } else if (command >= kMenuAccountBase &&
             command < kMenuAccountBase + g_accounts.size()) {
    const std::wstring id = g_accounts[command - kMenuAccountBase].id;
    if (g_switch_handler && !id.empty()) {
      g_switch_handler(id);
    }
  }
}

bool TrayIcon::HandleMessage(HWND window,
                             UINT message,
                             WPARAM wparam,
                             LPARAM lparam,
                             LRESULT* result) {
  // The title bar close button hides the window; process and local service
  // keep running so account switching stays available in the background.
  if (message == WM_CLOSE) {
    ShowWindow(window, SW_HIDE);
    g_hidden = true;
    *result = 0;
    return true;
  }

  // Menu commands can also arrive as WM_COMMAND when posted by the shell or
  // by tests; route the account range so switching works either way.
  if (message == WM_COMMAND &&
      LOWORD(wparam) >= kMenuAccountBase &&
      LOWORD(wparam) < kMenuAccountBase + g_accounts.size()) {
    const std::wstring id = g_accounts[LOWORD(wparam) - kMenuAccountBase].id;
    if (g_switch_handler && !id.empty()) {
      g_switch_handler(id);
    }
    *result = 0;
    return true;
  }

  if (message != kTrayCallbackMessage) {
    return false;
  }

  switch (LOWORD(lparam)) {
    case WM_LBUTTONUP:
    case WM_LBUTTONDBLCLK:
      ShowWindowFromTray(window);
      break;
    case WM_RBUTTONUP:
    case WM_CONTEXTMENU:
      ShowMenu(window);
      break;
    default:
      break;
  }
  *result = 0;
  return true;
}
