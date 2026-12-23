mod desktop;
use desktop::*;
use std::{
    collections::HashMap,
    mem::{size_of, zeroed},
    ptr::null_mut,
    sync::Mutex,
    time::Instant,
};
use windows_sys::Win32::{
    Foundation::*,
    NetworkManagement::IpHelper::*,
    System::{
        Diagnostics::ToolHelp::*, LibraryLoader::*, ProcessStatus::*, SystemInformation::*,
        Threading::*,
    },
};

#[repr(C)]
#[derive(Default)]
pub struct Sample {
    cpu: f64,
    total: u64,
    available: u64,
    download: f64,
    upload: f64,
    gpu: i32,
    temp: i32,
    watts: i32,
    clock: i32,
    used: u64,
    vram: u64,
    count: i32,
    active: i32,
    uptime: u64,
    cache: u64,
    fan: i32,
    mem_clock: i32,
    cores: [f32; 32],
    mhz: f32,
    read: f64,
    write: f64,
}
#[repr(C)]
pub struct Task {
    pid: u32,
    cpu: f32,
    ram: u64,
    name: [u16; 260],
    born: u64,
    parent: u32,
    tcp: i32,
    io: f64,
    gpu: f64,
    video: f64,
    net: f64,
}

#[derive(Default)]
struct State {
    cpu: Option<(u64, u64)>,
    network: Option<(Instant, HashMap<u64, (u64, u64)>)>,
    tasks: HashMap<(u32, u64), (Instant, u64, Option<u64>)>,
    counters: Option<Counters>,
    traffic_by_connection: TcpHistory,
    gpu: Option<Nvidia>,
    tried: bool,
}
static METER: Mutex<Option<State>> = Mutex::new(None);
fn ticks(t: FILETIME) -> u64 {
    ((t.dwHighDateTime as u64) << 32) | t.dwLowDateTime as u64
}
fn usage(prev: (u64, u64), current: (u64, u64)) -> f64 {
    let t = current.0.saturating_sub(prev.0);
    if t == 0 {
        return -1.0;
    }
    (100.0 - 100.0 * current.1.saturating_sub(prev.1) as f64 / t as f64).clamp(0.0, 100.0)
}
impl State {
    unsafe fn summary(&mut self, out: &mut Sample) {
        let (mut idle, mut k, mut u) = (zeroed(), zeroed(), zeroed());
        if GetSystemTimes(&mut idle, &mut k, &mut u) != 0 {
            let cur = (ticks(k) + ticks(u), ticks(idle));
            if let Some(p) = self.cpu.replace(cur) {
                out.cpu = usage(p, cur)
            }
        }
        let mut m: MEMORYSTATUSEX = zeroed();
        m.dwLength = size_of::<MEMORYSTATUSEX>() as u32;
        if GlobalMemoryStatusEx(&mut m) != 0 {
            out.total = m.ullTotalPhys;
            out.available = m.ullAvailPhys;
        }
        out.uptime = GetTickCount64();
    }
    unsafe fn traffic(&mut self, out: &mut Sample) {
        let mut table = null_mut();
        if GetIfTable2(&mut table) != 0 || table.is_null() {
            return;
        }
        let now = Instant::now();
        let mut interfaces = HashMap::new();
        let rows =
            std::slice::from_raw_parts((*table).Table.as_ptr(), (*table).NumEntries as usize);
        for r in rows {
            if r.OperStatus != 1
                || r.Type == 24
                || r.Type == 131
                || r.InterfaceAndOperStatusFlags._bitfield & 1 == 0
            {
                continue;
            }
            interfaces.insert(r.InterfaceLuid.Value, (r.InOctets, r.OutOctets));
        }
        FreeMibTable(table as _);
        if let Some((then, old)) = self.network.take() {
            let dt = now.duration_since(then).as_secs_f64().max(0.001);
            out.download = 0.0;
            out.upload = 0.0;
            for (id, (rx, tx)) in &interfaces {
                if let Some((a, b)) = old.get(id) {
                    out.download += rx.saturating_sub(*a) as f64 / dt;
                    out.upload += tx.saturating_sub(*b) as f64 / dt;
                }
            }
        }
        self.network = Some((now, interfaces));
    }
    unsafe fn processes(&mut self, rows: &mut [Task], out: &mut Sample) {
        let handle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if handle == INVALID_HANDLE_VALUE {
            return;
        }
        let mut entry: PROCESSENTRY32W = zeroed();
        entry.dwSize = size_of::<PROCESSENTRY32W>() as u32;
        let mut next = HashMap::new();
        let sockets = tcp_counts(&mut self.traffic_by_connection);
        let (gpu, video) = self.counters.as_mut().unwrap().apps();
        let mut ok = Process32FirstW(handle, &mut entry);
        let now = Instant::now();
        let threads = GetActiveProcessorCount(0xffff).max(1) as f64;
        while ok != 0 {
            out.count += 1;
            let pid = entry.th32ProcessID;
            let h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
            if !h.is_null() {
                let (mut born, mut end, mut kernel, mut user) =
                    (zeroed(), zeroed(), zeroed(), zeroed());
                if GetProcessTimes(h, &mut born, &mut end, &mut kernel, &mut user) != 0 {
                    let id = (pid, ticks(born));
                    let time = ticks(kernel) + ticks(user);
                    let mut pct = -1.0;
                    let mut io = -1.0;
                    let mut stats: IO_COUNTERS = zeroed();
                    let bytes = (GetProcessIoCounters(h, &mut stats) != 0).then(|| {
                        stats
                            .ReadTransferCount
                            .saturating_add(stats.WriteTransferCount)
                    });
                    if let Some((then, prev, old_bytes)) = self.tasks.get(&id) {
                        let elapsed = now.duration_since(*then).as_secs_f64().max(0.001);
                        if let (Some(b), Some(a)) = (bytes, *old_bytes) {
                            io = b.saturating_sub(a) as f64 / elapsed
                        }
                        pct = (time.saturating_sub(*prev) as f64 / 100000.0 / elapsed / threads)
                            .min(100.0);
                    }
                    next.insert(id, (now, time, bytes));
                    if let Some(slot) = rows.get_mut(out.active as usize) {
                        let mut mem: PROCESS_MEMORY_COUNTERS = zeroed();
                        let len = size_of::<PROCESS_MEMORY_COUNTERS>() as u32;
                        let ram = if K32GetProcessMemoryInfo(h, &mut mem, len) != 0 {
                            mem.WorkingSetSize as u64
                        } else {
                            0
                        };
                        *slot = Task {
                            pid,
                            cpu: pct as f32,
                            ram,
                            name: entry.szExeFile,
                            born: id.1,
                            parent: entry.th32ParentProcessID,
                            io,
                            tcp: sockets
                                .as_ref()
                                .map_or(-1, |s| s.get(&pid).map_or(0, |x| x.0)),
                            net: sockets
                                .as_ref()
                                .and_then(|s| s.get(&pid))
                                .map_or(-1., |x| x.1),
                            gpu: *gpu.get(&pid).unwrap_or(&-1.0),
                            video: *video.get(&pid).unwrap_or(&-1.0),
                        };
                        out.active += 1;
                    }
                }
                CloseHandle(h);
            }
            ok = Process32NextW(handle, &mut entry);
        }
        CloseHandle(handle);
        self.tasks = next;
    }
}
// The NVML library is loaded only from System32, only for the open system view.
struct Nvidia {
    module: usize,
    device: usize,
}
#[repr(C)]
struct Util {
    gpu: u32,
    memory: u32,
}
#[repr(C)]
struct Vram {
    total: u64,
    free: u64,
    used: u64,
}
macro_rules! symbol {
    ($lib:expr,$name:literal,$ty:ty) => {
        GetProcAddress($lib as _, concat!($name, "\0").as_ptr())
            .map(|p| std::mem::transmute::<unsafe extern "system" fn() -> isize, $ty>(p))
    };
}
type Init = unsafe extern "C" fn() -> i32;
impl Nvidia {
    unsafe fn open() -> Option<Self> {
        let name: Vec<u16> = "nvml.dll\0".encode_utf16().collect();
        let h = LoadLibraryExW(name.as_ptr(), null_mut(), LOAD_LIBRARY_SEARCH_SYSTEM32);
        if h.is_null() {
            return None;
        }
        if symbol!(h, "nvmlInit_v2", Init).map(|f| f()) != Some(0) {
            FreeLibrary(h);
            return None;
        }
        let mut gpu = Self {
            module: h as usize,
            device: 0,
        };
        type Get = unsafe extern "C" fn(u32, *mut usize) -> i32;
        if symbol!(h, "nvmlDeviceGetHandleByIndex_v2", Get)?(0, &mut gpu.device) != 0 {
            return None;
        }
        Some(gpu)
    }
    unsafe fn read(&self, out: &mut Sample) {
        let h = self.module;
        let d = self.device;
        let mut util: Util = zeroed();
        let mut mem: Vram = zeroed();
        type Load = unsafe extern "C" fn(usize, *mut Util) -> i32;
        type Memory = unsafe extern "C" fn(usize, *mut Vram) -> i32;
        type Sensor = unsafe extern "C" fn(usize, u32, *mut u32) -> i32;
        type Power = unsafe extern "C" fn(usize, *mut u32) -> i32;
        if let Some(f) = symbol!(h, "nvmlDeviceGetUtilizationRates", Load) {
            if f(d, &mut util) == 0 {
                out.gpu = util.gpu as i32;
            }
        }
        if let Some(f) = symbol!(h, "nvmlDeviceGetMemoryInfo", Memory) {
            if f(d, &mut mem) == 0 {
                out.used = mem.used;
                out.vram = mem.total;
            }
        }
        let mut v = 0;
        if let Some(f) = symbol!(h, "nvmlDeviceGetTemperature", Sensor) {
            if f(d, 0, &mut v) == 0 {
                out.temp = v as i32;
            }
        }
        if let Some(f) = symbol!(h, "nvmlDeviceGetPowerUsage", Power) {
            if f(d, &mut v) == 0 {
                out.watts = (v / 1000) as i32;
            }
        }
        if let Some(f) = symbol!(h, "nvmlDeviceGetFanSpeed", Power) {
            if f(d, &mut v) == 0 {
                out.fan = v as i32;
            }
        }
        if let Some(f) = symbol!(h, "nvmlDeviceGetClockInfo", Sensor) {
            if f(d, 2, &mut v) == 0 {
                out.mem_clock = v as i32;
            }
            if f(d, 0, &mut v) == 0 {
                out.clock = v as i32;
            }
        }
    }
}
impl Drop for Nvidia {
    fn drop(&mut self) {
        unsafe {
            if let Some(f) = symbol!(self.module, "nvmlShutdown", Init) {
                f();
            }
            FreeLibrary(self.module as _);
        }
    }
}
#[no_mangle]
pub extern "C" fn pause_metrics() {
    if let Ok(mut guard) = METER.lock() {
        *guard = None;
    }
}
/// Safety: caller owns one writable Sample and capacity writable, non-overlapping Task slots.
#[no_mangle]
pub unsafe extern "C" fn sample_metrics(
    out: *mut Sample,
    tasks: *mut Task,
    capacity: usize,
    full: i32,
) -> i32 {
    if out.is_null() || tasks.is_null() || capacity > 4096 {
        return 0;
    }
    let Ok(mut lock) = METER.lock() else {
        return 0;
    };
    let state = lock.get_or_insert_with(State::default);
    let mut s = Sample {
        cpu: -1.0,
        download: -1.0,
        upload: -1.0,
        gpu: -1,
        temp: -1,
        watts: -1,
        clock: -1,
        fan: -1,
        mem_clock: -1,
        cores: [-1.; 32],
        read: -1.,
        write: -1.,
        ..Default::default()
    };
    state.summary(&mut s);
    if full != 0 {
        state.traffic(&mut s);
        if full == 1 {
            state
                .counters
                .get_or_insert_with(|| Counters::new())
                .read(&mut s);
        }
        if !state.tried {
            state.gpu = Nvidia::open();
            state.tried = true;
        }
        if let Some(g) = &state.gpu {
            g.read(&mut s);
        }
        if capacity > 0 && full == 1 {
            state.processes(std::slice::from_raw_parts_mut(tasks, capacity), &mut s);
        }
    }
    out.write(s);
    1
}
#[test]
fn utilization() {
    assert_eq!(usage((100, 50), (200, 125)), 25.0);
    assert_eq!(usage((3, 1), (3, 1)), -1.0);
}
