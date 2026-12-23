use super::*;
use windows_sys::Win32::Security::*;
use windows_sys::Win32::System::{Performance::*, RemoteDesktop::ProcessIdToSessionId};

pub struct Counters {
    query: isize,
    fields: [isize; 6],
    apps: bool,
}
impl Drop for Counters {
    fn drop(&mut self) {
        unsafe {
            if self.query != 0 {
                PdhCloseQuery(self.query);
            }
        }
    }
}
fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
impl Counters {
    pub unsafe fn new() -> Self {
        let mut c = Self {
            query: 0,
            fields: [0; 6],
            apps: false,
        };
        if PdhOpenQueryW(std::ptr::null(), 0, &mut c.query) == 0 {
            for (i, s) in [
                r"\Processor(*)\% Processor Time",
                r"\Processor Information(_Total)\Processor Frequency",
                r"\PhysicalDisk(_Total)\Disk Read Bytes/sec",
                r"\PhysicalDisk(_Total)\Disk Write Bytes/sec",
            ]
            .iter()
            .enumerate()
            {
                PdhAddEnglishCounterW(c.query, wide(s).as_ptr(), 0, &mut c.fields[i]);
            }
        }
        c
    }
    unsafe fn visit(&self, i: usize, mut take: impl FnMut(&str, f64)) {
        let h = self.fields[i];
        if h == 0 {
            return;
        }
        let (mut size, mut n) = (0, 0);
        PdhGetFormattedCounterArrayW(h, PDH_FMT_DOUBLE, &mut size, &mut n, null_mut());
        if size == 0 || size > 32 * 1024 * 1024 {
            return;
        }
        let mut buf = vec![0u64; (size as usize + 7) / 8];
        let p = buf.as_mut_ptr() as *mut PDH_FMT_COUNTERVALUE_ITEM_W;
        if PdhGetFormattedCounterArrayW(h, PDH_FMT_DOUBLE, &mut size, &mut n, p) != 0
            || n as usize > buf.len() * 8 / size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>()
        {
            return;
        }
        for row in std::slice::from_raw_parts(p, n as usize) {
            if row.FmtValue.CStatus > 1 || row.szName.is_null() {
                continue;
            }
            let mut len = 0;
            while len < 256 && *row.szName.add(len) != 0 {
                len += 1
            }
            let v = row.FmtValue.Anonymous.doubleValue;
            if v.is_finite() && v >= 0. {
                take(
                    &String::from_utf16_lossy(std::slice::from_raw_parts(row.szName, len)),
                    v,
                )
            }
        }
    }
    unsafe fn single(&self, i: usize) -> f64 {
        let mut v: PDH_FMT_COUNTERVALUE = zeroed();
        if self.fields[i] != 0
            && PdhGetFormattedCounterValue(self.fields[i], PDH_FMT_DOUBLE, null_mut(), &mut v) == 0
            && v.CStatus <= 1
        {
            v.Anonymous.doubleValue
        } else {
            -1.
        }
    }
    pub unsafe fn read(&self, s: &mut Sample) {
        let mut m: PERFORMANCE_INFORMATION = zeroed();
        if K32GetPerformanceInfo(&mut m, size_of::<PERFORMANCE_INFORMATION>() as u32) != 0 {
            s.cache = (m.SystemCache * m.PageSize) as u64
        }
        if self.query == 0 || PdhCollectQueryData(self.query) != 0 {
            return;
        }
        self.visit(0, |k, v| {
            if let Ok(j) = k.parse::<usize>() {
                if j < 32 {
                    s.cores[j] = v.min(100.) as f32
                }
            }
        });
        s.mhz = self.single(1) as f32;
        s.read = self.single(2);
        s.write = self.single(3);
    }
    pub unsafe fn apps(&mut self) -> (HashMap<u32, f64>, HashMap<u32, f64>) {
        let (mut engines, mut video) = (HashMap::<u32, f64>::new(), HashMap::new());
        if self.query != 0 && !self.apps {
            self.apps = true;
            PdhAddEnglishCounterW(
                self.query,
                wide(r"\GPU Engine(*)\Utilization Percentage").as_ptr(),
                0,
                &mut self.fields[4],
            );
            PdhAddEnglishCounterW(
                self.query,
                wide(r"\GPU Process Memory(*)\Dedicated Usage").as_ptr(),
                0,
                &mut self.fields[5],
            );
        }
        fn pid(s: &str) -> Option<u32> {
            s.strip_prefix("pid_")?.split('_').next()?.parse().ok()
        }
        self.visit(4, |name, v| {
            if let Some(id) = pid(name) {
                let n = engines.entry(id).or_default();
                *n = n.max(v.min(100.))
            }
        });
        self.visit(5, |name, v| {
            if let Some(id) = pid(name) {
                *video.entry(id).or_default() += v
            }
        });
        (engines, video)
    }
}
pub type TcpHistory = HashMap<Vec<u32>, (Instant, u64)>;
unsafe fn tcp_bytes(row: &[u32]) -> Option<u64> {
    let mut rw: TCP_ESTATS_DATA_RW_v0 = zeroed();
    let mut d: TCP_ESTATS_DATA_ROD_v0 = zeroed();
    let rwptr = &mut rw as *mut _ as *mut u8;
    let data = &mut d as *mut _ as *mut u8;
    let len = size_of::<TCP_ESTATS_DATA_ROD_v0>() as u32;
    let code = if row.len() == 6 {
        GetPerTcpConnectionEStats(
            row.as_ptr() as _,
            TcpConnectionEstatsData,
            rwptr,
            0,
            1,
            null_mut(),
            0,
            0,
            data,
            0,
            len,
        )
    } else {
        let mut v6 = [0u32; 13];
        v6[0] = row[12];
        v6[1..].copy_from_slice(&row[..12]);
        if size_of::<MIB_TCP6ROW>() != 52 {
            return None;
        }
        GetPerTcp6ConnectionEStats(
            v6.as_ptr() as _,
            TcpConnectionEstatsData,
            rwptr,
            0,
            1,
            null_mut(),
            0,
            0,
            data,
            0,
            len,
        )
    };
    if code != 0 || rw.EnableCollection == 0 {
        return None;
    }
    Some(d.DataBytesIn.saturating_add(d.DataBytesOut))
}
pub unsafe fn tcp_counts(previous: &mut TcpHistory) -> Option<HashMap<u32, (i32, f64)>> {
    let mut current = HashMap::new();
    let time = Instant::now();
    let mut map = HashMap::new();
    for (family, stride, state, pid) in [(2, 6, 0, 5), (23, 14, 12, 13)] {
        let mut n = 0;
        GetExtendedTcpTable(null_mut(), &mut n, 0, family, TCP_TABLE_OWNER_PID_ALL, 0);
        if n < 4 || n > 16777216 {
            return None;
        }
        let mut rows = vec![0u32; (n as usize + 3) / 4];
        if GetExtendedTcpTable(
            rows.as_mut_ptr() as _,
            &mut n,
            0,
            family,
            TCP_TABLE_OWNER_PID_ALL,
            0,
        ) != 0
        {
            return None;
        }
        for r in rows[1..].chunks_exact(stride).take(rows[0] as usize) {
            if r[state] == 5 {
                let item = map.entry(r[pid]).or_insert((0, -1.0_f64));
                item.0 += 1;
                if let Some(total) = tcp_bytes(r) {
                    if let Some((t, old)) = previous.get(r) {
                        item.1 = item.1.max(0.)
                            + total.saturating_sub(*old) as f64
                                / time.duration_since(*t).as_secs_f64().max(0.001);
                    }
                    current.insert(r.to_vec(), (time, total));
                }
            }
        }
    }
    *previous = current;
    Some(map)
}

// Only current-session desktop applications, never system services or elevated helpers.
unsafe fn allowed(h: HANDLE, pid: u32, born: u64) -> bool {
    let (mut a, mut b, mut critical) = (0, 0, 1);
    if pid <= 4
        || pid == GetCurrentProcessId()
        || ProcessIdToSessionId(pid, &mut a) == 0
        || ProcessIdToSessionId(GetCurrentProcessId(), &mut b) == 0
        || a != b
        || a == 0
        || IsProcessCritical(h, &mut critical) == 0
        || critical != 0
    {
        return false;
    }
    let (mut t, mut e, mut k, mut u) = (zeroed(), zeroed(), zeroed(), zeroed());
    if GetProcessTimes(h, &mut t, &mut e, &mut k, &mut u) == 0 || ticks(t) != born {
        return false;
    }
    let mut token = null_mut();
    if OpenProcessToken(h, TOKEN_QUERY, &mut token) == 0 {
        return false;
    }
    let mut elevated: TOKEN_ELEVATION = zeroed();
    let mut size = 0;
    let ok = GetTokenInformation(
        token,
        TokenElevation,
        &mut elevated as *mut _ as _,
        size_of::<TOKEN_ELEVATION>() as u32,
        &mut size,
    );
    CloseHandle(token);
    if ok == 0 || elevated.TokenIsElevated != 0 {
        return false;
    }
    let mut path = [0u16; 2048];
    let mut len = path.len() as u32;
    if QueryFullProcessImageNameW(h, 0, path.as_mut_ptr(), &mut len) == 0 {
        return false;
    }
    let path = String::from_utf16_lossy(&path[..len as usize]).to_lowercase();
    let mut win = [0u16; 512];
    let n = GetWindowsDirectoryW(win.as_mut_ptr(), 512) as usize;
    n > 0
        && n < 512
        && !path.starts_with(&(String::from_utf16_lossy(&win[..n]).to_lowercase() + "\\"))
        && !path.contains("\\windows defender\\")
        && !path.contains("\\windowsapps\\microsoft.")
        && ![
            "\\brenido.exe",
            "\\brabor.exe",
            "\\msmpeng.exe",
            "\\securityhealthservice.exe",
            "\\lsass.exe",
            "\\winlogon.exe",
            "\\csrss.exe",
            "\\svchost.exe",
            "\\services.exe",
        ]
        .iter()
        .any(|s| path.ends_with(s))
}
#[no_mangle]
pub unsafe extern "C" fn app_control(pid: u32, born: u64, action: u32, arg: usize) -> i64 {
    let rights = match action {
        1 => PROCESS_TERMINATE,
        2 | 3 => PROCESS_SET_INFORMATION,
        4 | 5 => PROCESS_SUSPEND_RESUME,
        0 | 6 | 7 => 0,
        _ => return -1,
    };
    let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | rights, 0, pid);
    if h.is_null() {
        return -1;
    }
    let result = if !allowed(h, pid, born) {
        -1
    } else {
        match action {
            0 => 1,
            1 => TerminateProcess(h, 1) as i64,
            2 => {
                if matches!(
                    arg as u32,
                    IDLE_PRIORITY_CLASS
                        | BELOW_NORMAL_PRIORITY_CLASS
                        | NORMAL_PRIORITY_CLASS
                        | ABOVE_NORMAL_PRIORITY_CLASS
                ) {
                    SetPriorityClass(h, arg as u32) as i64
                } else {
                    0
                }
            }
            3 => {
                let (mut x, mut all) = (0, 0);
                if GetProcessAffinityMask(h, &mut x, &mut all) != 0 && arg != 0 && arg & all == arg
                {
                    SetProcessAffinityMask(h, arg) as i64
                } else {
                    0
                }
            }
            4 | 5 => {
                let lib = GetModuleHandleW(wide("ntdll.dll").as_ptr());
                let f = if action == 4 {
                    b"NtSuspendProcess\0"
                } else {
                    b"NtResumeProcess\0\0"
                };
                if let Some(p) = GetProcAddress(lib, f.as_ptr()) {
                    let call: unsafe extern "system" fn(HANDLE) -> i32 = std::mem::transmute(p);
                    (call(h) == 0) as i64
                } else {
                    0
                }
            }
            6 => GetPriorityClass(h) as i64,
            7 => {
                let (mut x, mut all) = (0, 0);
                if GetProcessAffinityMask(h, &mut x, &mut all) != 0 {
                    x as i64
                } else {
                    0
                }
            }
            _ => 0,
        }
    };
    CloseHandle(h);
    result
}

#[no_mangle]
pub unsafe extern "C" fn frame_lows(samples: *const f64, n: usize, permille: usize) -> f64 {
    if samples.is_null() || n < 2 || n > 2000000 || permille == 0 || permille > 1000 {
        return 0.;
    }
    let mut a: Vec<_> = std::slice::from_raw_parts(samples, n)
        .iter()
        .copied()
        .filter(|x| x.is_finite() && *x > 0.)
        .collect();
    if a.is_empty() {
        return 0.;
    }
    a.sort_unstable_by(|a, b| b.total_cmp(a));
    let k = (a.len() * permille + 999) / 1000;
    1000. * k as f64 / a[..k].iter().sum::<f64>()
}
#[test]
fn lows() {
    let a = [10., 10., 20., 10.];
    unsafe {
        assert_eq!(frame_lows(a.as_ptr(), 4, 10), 50.);
        assert_eq!(app_control(GetCurrentProcessId(), 0, 1, 0), -1);
    }
}

#[no_mangle]
pub unsafe extern "C" fn verify_program(path: *const u16) -> i32 {
    use windows_sys::Win32::Security::WinTrust::*;
    if path.is_null() {
        return -1;
    }
    let mut file: WINTRUST_FILE_INFO = zeroed();
    file.cbStruct = size_of::<WINTRUST_FILE_INFO>() as u32;
    file.pcwszFilePath = path;
    let mut data: WINTRUST_DATA = zeroed();
    data.cbStruct = size_of::<WINTRUST_DATA>() as u32;
    data.dwUIChoice = WTD_UI_NONE;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.Anonymous.pFile = &mut file;
    data.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    let mut action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    let status = WinVerifyTrustEx(null_mut(), &mut action, &mut data);
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrustEx(null_mut(), &mut action, &mut data);
    status
}
