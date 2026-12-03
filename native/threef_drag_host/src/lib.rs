use windows_sys::Win32::Foundation::{HWND, LPARAM, WPARAM};
use windows_sys::Win32::UI::Input::KeyboardAndMouse::ReleaseCapture;
use windows_sys::Win32::UI::WindowsAndMessaging::{
    IsWindow, IsZoomed, SendMessageW, ShowWindow, HTCAPTION, SW_MAXIMIZE, SW_RESTORE,
    WM_NCLBUTTONDOWN,
};

/// Returns the native drag host ABI version.
#[no_mangle]
pub extern "C" fn threef_drag_host_version() -> u32 {
    1
}

/// Releases mouse capture and initiates native Win32 caption dragging on `hwnd`.
/// Returns 1 if `hwnd` is a valid window and the drag message was dispatched, 0 otherwise.
#[no_mangle]
pub extern "C" fn threef_begin_caption_drag(hwnd: isize) -> i32 {
    if hwnd == 0 {
        return 0;
    }
    let handle = hwnd as HWND;
    unsafe {
        if IsWindow(handle) == 0 {
            return 0;
        }
        ReleaseCapture();
        SendMessageW(
            handle,
            WM_NCLBUTTONDOWN,
            HTCAPTION as WPARAM,
            0 as LPARAM,
        );
    }
    1
}

/// Toggles between maximized and restored state for `hwnd`.
/// Returns 2 if restored, 1 if maximized, or 0 if `hwnd` is invalid.
#[no_mangle]
pub extern "C" fn threef_toggle_maximize_restore(hwnd: isize) -> i32 {
    if hwnd == 0 {
        return 0;
    }
    let handle = hwnd as HWND;
    unsafe {
        if IsWindow(handle) == 0 {
            return 0;
        }
        if IsZoomed(handle) != 0 {
            ShowWindow(handle, SW_RESTORE);
            2
        } else {
            ShowWindow(handle, SW_MAXIMIZE);
            1
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn version_is_one() {
        assert_eq!(threef_drag_host_version(), 1);
    }

    #[test]
    fn null_hwnd_returns_zero() {
        assert_eq!(threef_begin_caption_drag(0), 0);
        assert_eq!(threef_toggle_maximize_restore(0), 0);
    }
}
