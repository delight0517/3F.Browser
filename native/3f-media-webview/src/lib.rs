//! Rust-owned WebView2 host for the 3F course-video popup.
//!
//! All exports must run on the WinForms UI STA that owns parent_hwnd. Cookie
//! values are accepted only in memory, restricted to hongik.ac.kr, and never
//! logged or written to disk. WebView2 uses a private controller profile.

use serde::Deserialize;
use std::{
    cell::RefCell,
    collections::HashMap,
    ffi::c_void,
    panic::{catch_unwind, AssertUnwindSafe},
    slice,
    sync::atomic::{AtomicU64, Ordering},
};
use url::Url;
use webview2_com::{
    CoTaskMemPWSTR, CoreWebView2EnvironmentOptions,
    CreateCoreWebView2ControllerCompletedHandler, CreateCoreWebView2EnvironmentCompletedHandler,
    Error as WebViewError, Microsoft::Web::WebView2::Win32::*,
    NavigationStartingEventHandler, NewWindowRequestedEventHandler,
};
use windows::{
    core::{HSTRING, Interface, PCWSTR, PWSTR},
    Win32::{Foundation::{E_POINTER, HWND, RECT}},
};

#[derive(Deserialize, zeroize::Zeroize, zeroize::ZeroizeOnDrop)]
#[serde(rename_all = "camelCase")]
struct CookieInput {
    name: String,
    value: String,
    domain: String,
    path: String,
    #[serde(default)]
    secure: bool,
    #[serde(default)]
    http_only: bool,
    #[serde(default)]
    same_site: String,
    expires: Option<f64>,
}

struct MediaHost {
    controller: ICoreWebView2Controller,
    webview: ICoreWebView2,
    navigation_token: i64,
    popup_token: i64,
}

thread_local! {
    static HOSTS: RefCell<HashMap<u64, MediaHost>> = RefCell::new(HashMap::new());
}
static NEXT_ID: AtomicU64 = AtomicU64::new(1);

fn allowed_host(host: &str) -> bool {
    let host = host.trim_end_matches('.').to_ascii_lowercase();
    host == "cn2.hongik.ac.kr" || host.ends_with(".hongik.ac.kr")
}

fn valid_course_url(raw: &str) -> bool {
    if raw == "about:blank" {
        return true;
    }
    if let Some(blob_url) = raw.strip_prefix("blob:") {
        return valid_course_url(blob_url);
    }
    let Ok(url) = Url::parse(raw) else { return false };
    url.scheme() == "https"
        && url.host_str().is_some_and(allowed_host)
        && url.username().is_empty()
        && url.password().is_none()
}

fn valid_cookie_domain(domain: &str) -> bool {
    let host = domain.trim_start_matches('.').to_ascii_lowercase();
    host == "hongik.ac.kr" || host.ends_with(".hongik.ac.kr")
}

fn read_utf16(ptr: *const u16) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    let mut len = 0usize;
    while len < 32_768 {
        if unsafe { *ptr.add(len) } == 0 {
            return String::from_utf16(unsafe { slice::from_raw_parts(ptr, len) }).ok();
        }
        len += 1;
    }
    None
}

fn wide(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

fn create_environment(user_data_dir: &str) -> Result<ICoreWebView2Environment, String> {
    let data = wide(user_data_dir);
    let options: ICoreWebView2EnvironmentOptions =
        CoreWebView2EnvironmentOptions::default().into();
    let (tx, rx) = std::sync::mpsc::channel();
    CreateCoreWebView2EnvironmentCompletedHandler::wait_for_async_operation(
        Box::new(move |handler| unsafe {
            CreateCoreWebView2EnvironmentWithOptions(
                PCWSTR::null(),
                PCWSTR(data.as_ptr()),
                &options,
                &handler,
            )
            .map_err(WebViewError::WindowsError)
        }),
        Box::new(move |status, environment| {
            tx.send((status, environment))
                .map_err(|_| windows::core::Error::from_hresult(E_POINTER))?;
            Ok(())
        }),
    )
    .map_err(|error| error.to_string())?;

    let (status, environment) = rx.recv().map_err(|error| error.to_string())?;
    status.map_err(|error| error.to_string())?;
    environment
        .ok_or_else(|| "WebView2 environment callback returned no object".to_string())
}

fn create_controller(
    environment: &ICoreWebView2Environment,
    parent: HWND,
) -> Result<ICoreWebView2Controller, String> {
    let environment10: ICoreWebView2Environment10 =
        environment.cast().map_err(|error| error.to_string())?;
    let options = unsafe {
        environment10
            .CreateCoreWebView2ControllerOptions()
            .map_err(|error| error.to_string())?
    };
    unsafe {
        options
            .SetIsInPrivateModeEnabled(true)
            .map_err(|error| error.to_string())?;
    }

    let (tx, rx) = std::sync::mpsc::channel();
    CreateCoreWebView2ControllerCompletedHandler::wait_for_async_operation(
        Box::new(move |handler| unsafe {
            environment10
                .CreateCoreWebView2ControllerWithOptions(parent, &options, &handler)
                .map_err(WebViewError::WindowsError)
        }),
        Box::new(move |status, controller| {
            tx.send((status, controller))
                .map_err(|_| windows::core::Error::from_hresult(E_POINTER))?;
            Ok(())
        }),
    )
    .map_err(|error| error.to_string())?;

    let (status, controller) = rx.recv().map_err(|error| error.to_string())?;
    status.map_err(|error| error.to_string())?;
    controller.ok_or_else(|| "WebView2 controller callback returned no object".to_string())
}

fn add_cookies(webview: &ICoreWebView2, cookies: Vec<CookieInput>) -> Result<(), String> {
    let webview2: ICoreWebView2_2 = webview.cast().map_err(|error| error.to_string())?;
    let manager = unsafe { webview2.CookieManager().map_err(|error| error.to_string())? };
    for input in cookies {
        if !valid_cookie_domain(&input.domain)
            || input.name.is_empty()
            || input.name.contains(['\r', '\n', ';'])
            || input.value.contains(['\r', '\n'])
            || input.path.is_empty()
            || !input.path.starts_with('/')
        {
            continue;
        }
        let name = HSTRING::from(&input.name);
        let value = HSTRING::from(&input.value);
        let domain = HSTRING::from(&input.domain);
        let path = HSTRING::from(&input.path);
        let cookie = unsafe {
            manager
                .CreateCookie(&name, &value, &domain, &path)
                .map_err(|error| error.to_string())?
        };
        unsafe {
            cookie
                .SetIsSecure(input.secure)
                .and_then(|_| cookie.SetIsHttpOnly(input.http_only))
                .and_then(|_| {
                    let same_site = match input.same_site.to_ascii_lowercase().as_str() {
                        "none" => COREWEBVIEW2_COOKIE_SAME_SITE_KIND_NONE,
                        "strict" => COREWEBVIEW2_COOKIE_SAME_SITE_KIND_STRICT,
                        _ => COREWEBVIEW2_COOKIE_SAME_SITE_KIND_LAX,
                    };
                    cookie.SetSameSite(same_site)
                })
                .map_err(|error| error.to_string())?;
            if let Some(expires) = input.expires.filter(|value| value.is_finite() && *value > 0.0) {
                cookie.SetExpires(expires).map_err(|error| error.to_string())?;
            }
            manager
                .AddOrUpdateCookie(&cookie)
                .map_err(|error| error.to_string())?;
        }
    }
    Ok(())
}

fn create_host(
    parent: HWND,
    url: &str,
    user_data_dir: &str,
    cookies: Vec<CookieInput>,
    width: i32,
    height: i32,
) -> Result<MediaHost, String> {
    if !valid_course_url(url) || url == "about:blank" || user_data_dir.is_empty() {
        return Err("invalid course media host parameters".to_string());
    }
    let environment = create_environment(user_data_dir)?;
    let controller = create_controller(&environment, parent)?;
    let webview = unsafe {
        controller
            .CoreWebView2()
            .map_err(|error| error.to_string())?
    };

    let settings = unsafe { webview.Settings().map_err(|error| error.to_string())? };
    let settings4: ICoreWebView2Settings4 =
        settings.cast().map_err(|error| error.to_string())?;
    unsafe {
        settings
            .SetAreDevToolsEnabled(false)
            .and_then(|_| settings.SetAreDefaultContextMenusEnabled(false))
            .and_then(|_| settings4.SetIsPasswordAutosaveEnabled(false))
            .map_err(|error| error.to_string())?;
        controller
            .SetBounds(RECT {
                left: 0,
                top: 0,
                right: width.max(1),
                bottom: height.max(1),
            })
            .and_then(|_| controller.SetIsVisible(true))
            .map_err(|error| error.to_string())?;
    }

    add_cookies(&webview, cookies)?;

    let navigation = NavigationStartingEventHandler::create(Box::new(|_sender, args| {
        if let Some(args) = args {
            let mut uri = PWSTR::null();
            unsafe { args.Uri(&mut uri)? };
            let target = CoTaskMemPWSTR::from(uri).to_string();
            if !valid_course_url(&target) {
                unsafe { args.SetCancel(true)? };
            }
        }
        Ok(())
    }));
    let mut navigation_token = 0i64;
    unsafe {
        webview
            .add_NavigationStarting(&navigation, &mut navigation_token)
            .map_err(|error| error.to_string())?;
    }

    let popup = NewWindowRequestedEventHandler::create(Box::new(|_sender, args| {
        if let Some(args) = args {
            unsafe { args.SetHandled(true)? };
        }
        Ok(())
    }));
    let mut popup_token = 0i64;
    unsafe {
        webview
            .add_NewWindowRequested(&popup, &mut popup_token)
            .map_err(|error| error.to_string())?;
    }

    let target = wide(url);
    unsafe {
        webview
            .Navigate(PCWSTR(target.as_ptr()))
            .map_err(|error| error.to_string())?;
    }
    drop((navigation, popup));

    Ok(MediaHost {
        controller,
        webview,
        navigation_token,
        popup_token,
    })
}

/// Creates an isolated WebView2 child under the supplied WinForms panel HWND.
/// Returns 0 for invalid inputs or native initialization errors.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn threef_media_create(
    parent_hwnd: *mut c_void,
    url_utf16: *const u16,
    user_data_utf16: *const u16,
    cookies_json: *const u8,
    cookies_len: usize,
    width: i32,
    height: i32,
) -> u64 {
    catch_unwind(AssertUnwindSafe(|| {
        if parent_hwnd.is_null() || cookies_len > 1_048_576 {
            return 0;
        }
        let (Some(url), Some(user_data_dir)) =
            (read_utf16(url_utf16), read_utf16(user_data_utf16))
        else {
            return 0;
        };
        if !valid_course_url(&url) || url == "about:blank" || user_data_dir.is_empty() {
            return 0;
        }
        let cookies = if cookies_len == 0 {
            Vec::new()
        } else {
            if cookies_json.is_null() {
                return 0;
            }
            match serde_json::from_slice::<Vec<CookieInput>>(unsafe {
                slice::from_raw_parts(cookies_json, cookies_len)
            }) {
                Ok(cookies) => cookies,
                Err(_) => return 0,
            }
        };

        let parent = HWND(parent_hwnd);
        match create_host(parent, &url, &user_data_dir, cookies, width, height) {
            Ok(host) => {
                let id = NEXT_ID.fetch_add(1, Ordering::Relaxed).max(1);
                HOSTS.with(|hosts| {
                    hosts.borrow_mut().insert(id, host);
                });
                id
            }
            Err(_) => 0,
        }
    }))
    .unwrap_or(0)
}

/// Updates child WebView bounds. Call from the same UI STA as create.
#[unsafe(no_mangle)]
pub extern "system" fn threef_media_resize(id: u64, width: i32, height: i32) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        HOSTS.with(|hosts| {
            let hosts = hosts.borrow();
            let Some(host) = hosts.get(&id) else { return 0 };
            unsafe {
                host.controller
                    .SetBounds(RECT {
                        left: 0,
                        top: 0,
                        right: width.max(1),
                        bottom: height.max(1),
                    })
                    .is_ok() as i32
            }
        })
    }))
    .unwrap_or(0)
}

/// Closes a WebView2 child. Call from the same UI STA as create.
#[unsafe(no_mangle)]
pub extern "system" fn threef_media_close(id: u64) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        HOSTS.with(|hosts| {
            let Some(host) = hosts.borrow_mut().remove(&id) else {
                return 1;
            };
            unsafe {
                let _ = host.webview.remove_NavigationStarting(host.navigation_token);
                let _ = host.webview.remove_NewWindowRequested(host.popup_token);
                host.controller.Close().is_ok() as i32
            }
        })
    }))
    .unwrap_or(0)
}


