#include "flutter_window.h"

#include <optional>
#include <string>
#include <vector>

#include "tray_icon.h"
#include "utils.h"

#include "flutter/generated_plugin_registrant.h"

FlutterWindow::FlutterWindow(const flutter::DartProject& project)
    : project_(project) {}

FlutterWindow::~FlutterWindow() {}

bool FlutterWindow::OnCreate() {
  if (!Win32Window::OnCreate()) {
    return false;
  }

  RECT frame = GetClientArea();

  // The size here must match the window dimensions to avoid unnecessary surface
  // creation / destruction in the startup path.
  flutter_controller_ = std::make_unique<flutter::FlutterViewController>(
      frame.right - frame.left, frame.bottom - frame.top, project_);
  // Ensure that basic setup of the controller was successful.
  if (!flutter_controller_->engine() || !flutter_controller_->view()) {
    return false;
  }
  RegisterPlugins(flutter_controller_->engine());
  SetChildContent(flutter_controller_->view()->GetNativeWindow());

  flutter_controller_->engine()->SetNextFrameCallback([&]() {
    this->Show();
  });

  // Flutter can complete the first frame before the "show window" callback is
  // registered. The following call ensures a frame is pending to ensure the
  // window is shown. It is a no-op if the first frame hasn't completed yet.
  flutter_controller_->ForceRedraw();

  // Tray bridge: Dart pushes tooltip + account list, native pushes back the
  // account the user picked from the tray menu.
  tray_channel_ =
      std::make_unique<flutter::MethodChannel<flutter::EncodableValue>>(
          flutter_controller_->engine()->messenger(), "pen_accounts/tray",
          &flutter::StandardMethodCodec::GetInstance());
  tray_channel_->SetMethodCallHandler(
      [](const flutter::MethodCall<flutter::EncodableValue>& call,
         std::unique_ptr<flutter::MethodResult<flutter::EncodableValue>>
             result) {
        if (call.method_name() != "update") {
          result->NotImplemented();
          return;
        }
        const auto* arguments =
            std::get_if<flutter::EncodableMap>(call.arguments());
        if (arguments == nullptr) {
          result->Success();
          return;
        }

        std::wstring tooltip;
        std::vector<TrayIcon::AccountItem> accounts;
        auto tooltip_it = arguments->find(flutter::EncodableValue("tooltip"));
        if (tooltip_it != arguments->end()) {
          if (const auto* value =
                  std::get_if<std::string>(&tooltip_it->second)) {
            tooltip = Utf16FromUtf8(*value);
          }
        }
        auto accounts_it = arguments->find(flutter::EncodableValue("accounts"));
        if (accounts_it != arguments->end()) {
          if (const auto* list =
                  std::get_if<flutter::EncodableList>(&accounts_it->second)) {
            for (const auto& entry : *list) {
              const auto* map = std::get_if<flutter::EncodableMap>(&entry);
              if (map == nullptr) {
                continue;
              }
              TrayIcon::AccountItem item;
              auto id_it = map->find(flutter::EncodableValue("id"));
              if (id_it != map->end()) {
                if (const auto* id = std::get_if<std::string>(&id_it->second)) {
                  item.id = Utf16FromUtf8(*id);
                }
              }
              auto label_it = map->find(flutter::EncodableValue("label"));
              if (label_it != map->end()) {
                if (const auto* label =
                        std::get_if<std::string>(&label_it->second)) {
                  item.label = Utf16FromUtf8(*label);
                }
              }
              auto active_it = map->find(flutter::EncodableValue("active"));
              if (active_it != map->end()) {
                if (const auto* active = std::get_if<bool>(&active_it->second)) {
                  item.active = *active;
                }
              }
              if (!item.id.empty()) {
                accounts.push_back(std::move(item));
              }
            }
          }
        }

        TrayIcon::UpdateContent(tooltip, accounts);
        result->Success();
      });

  // Route a tray menu pick back to Dart so the switch goes through the service.
  HWND window_handle = GetHandle();
  TrayIcon::SetSwitchHandler([this, window_handle](const std::wstring& account_id) {
    this->SendSwitchToDart(window_handle, account_id);
  });

  return true;
}

void FlutterWindow::SendSwitchToDart(HWND window,
                                     const std::wstring& account_id) {
  if (!tray_channel_) {
    return;
  }
  // Bring the window back so the user sees the result of the switch.
  if (window != nullptr) {
    ::ShowWindow(window, SW_SHOW);
    ::ShowWindow(window, SW_RESTORE);
    ::SetForegroundWindow(window);
  }
  tray_channel_->InvokeMethod(
      "switch",
      std::make_unique<flutter::EncodableValue>(Utf8FromUtf16(account_id.c_str())));
}

void FlutterWindow::OnDestroy() {
  if (flutter_controller_) {
    flutter_controller_ = nullptr;
  }

  Win32Window::OnDestroy();
}

LRESULT
FlutterWindow::MessageHandler(HWND hwnd, UINT const message,
                              WPARAM const wparam,
                              LPARAM const lparam) noexcept {
  // Give Flutter, including plugins, an opportunity to handle window messages.
  if (flutter_controller_) {
    std::optional<LRESULT> result =
        flutter_controller_->HandleTopLevelWindowProc(hwnd, message, wparam,
                                                      lparam);
    if (result) {
      return *result;
    }
  }

  switch (message) {
    case WM_FONTCHANGE:
      flutter_controller_->engine()->ReloadSystemFonts();
      break;
  }

  return Win32Window::MessageHandler(hwnd, message, wparam, lparam);
}
