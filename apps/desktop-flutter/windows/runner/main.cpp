#include <windows.h>

#include <dwmapi.h>
#include <flutter/dart_project.h>
#include <flutter/flutter_view_controller.h>

#include "flutter_window.h"
#include "utils.h"

#pragma comment(lib, "dwmapi.lib")

int APIENTRY wWinMain(_In_ HINSTANCE instance, _In_opt_ HINSTANCE prev,
                      _In_ wchar_t *command_line, _In_ int show_command) {
  // Attach to console when present (e.g., 'flutter run') or create a
  // new console when running with a debugger.
  if (!::AttachConsole(ATTACH_PARENT_PROCESS) && ::IsDebuggerPresent()) {
    CreateAndAttachConsole();
  }

  // Initialize COM, so that it is available for use in the library and/or
  // plugins.
  ::CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);

  flutter::DartProject project(L"data");

  std::vector<std::string> command_line_arguments =
      GetCommandLineArguments();

  project.set_dart_entrypoint_arguments(std::move(command_line_arguments));

  FlutterWindow window(project);
  Win32Window::Point origin(60, 40);
  // The UI is laid out for 1280 width; give enough height so three rows of
  // account cards fit without scrolling. Keep this source ASCII-only: MSVC
  // parses it with the local code page when there is no BOM.
  Win32Window::Size size(1360, 900);
  if (!window.Create(L"Pen \u8D26\u53F7\u5207\u6362\u5668", origin, size)) {
    return EXIT_FAILURE;
  }
  // Dark title bar to match the dark UI.
  HWND handle = window.GetHandle();
  if (handle != nullptr) {
    BOOL dark_title = TRUE;
    ::DwmSetWindowAttribute(handle, 20, &dark_title, sizeof(dark_title));
  }
  window.SetQuitOnClose(true);

  ::MSG msg;
  while (::GetMessage(&msg, nullptr, 0, 0)) {
    ::TranslateMessage(&msg);
    ::DispatchMessage(&msg);
  }

  ::CoUninitialize();
  return EXIT_SUCCESS;
}