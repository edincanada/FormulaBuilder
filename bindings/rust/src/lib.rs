/*
 * Copyright 2026 Ed Arvelaez
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

//! Explicit-path, dependency-free ABI-v1 binding. Libraries stay loaded for process lifetime.
use std::{ffi::{c_char, c_void, CString}, path::Path, rc::Rc};
pub type Result<T> = std::result::Result<T, String>;
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Value { pub kind: i32, pub flags: u32, pub low: u64, pub high: u64 }
impl Value {
    pub fn boolean(v: bool) -> Self { Self { kind: 0, low: v as u64, ..Self::default() } }
    pub fn int32(v: i32) -> Self { Self { kind: 1, low: v as i64 as u64, ..Self::default() } }
    pub fn int64(v: i64) -> Self { Self { kind: 2, low: v as u64, ..Self::default() } }
    pub fn single(v: f32) -> Self { Self { kind: 3, low: v.to_bits() as u64, ..Self::default() } }
    pub fn double(v: f64) -> Self { Self { kind: 4, low: v.to_bits(), ..Self::default() } }
    pub fn decimal(coefficient: u128, negative: bool, scale: u8) -> Result<Self> {
        if coefficient >> 96 != 0 || scale > 28 { return Err("Decimal exceeds 96 bits or scale 28".into()); }
        Ok(Self { kind: 5, flags: ((negative as u32) << 31) | ((scale as u32) << 16), low: coefficient as u64, high: (coefficient >> 64) as u64 })
    }
}

// Raw declarations describe the public C ABI; pointers/lengths must satisfy bindings/c/formulabuilder.h.
pub mod raw {
    use super::Value;
    pub type Version = unsafe extern "C" fn() -> i32;
    pub type Create = unsafe extern "C" fn(*const u8, i32, *mut i64) -> i32;
    pub type RegistryCreate = unsafe extern "C" fn(*mut i64) -> i32;
    pub type Register = unsafe extern "C" fn(i64, *const u8, i32, *const u8, i32) -> i32;
    pub type Compile = unsafe extern "C" fn(i64, *const u8, i32, *const u8, i32, *mut i64) -> i32;
    pub type Release = unsafe extern "C" fn(i64) -> i32;
    pub type Set = unsafe extern "C" fn(i64, *const u8, i32, *const Value) -> i32;
    pub type Evaluate = unsafe extern "C" fn(i64, *mut Value) -> i32;
    pub type Error = unsafe extern "C" fn(*mut u8, i32) -> i32;
}
#[cfg(windows)]
#[link(name = "kernel32")]
extern "system" { fn LoadLibraryW(path: *const u16) -> *mut c_void; fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *mut c_void; }
#[cfg(unix)]
#[cfg_attr(any(target_os = "linux", target_os = "android"), link(name = "dl"))]
extern "C" { fn dlopen(path: *const c_char, flags: i32) -> *mut c_void; fn dlsym(module: *mut c_void, name: *const c_char) -> *mut c_void; }
unsafe fn open(path: &Path) -> Result<*mut c_void> {
    #[cfg(windows)] let module = {
        use std::os::windows::ffi::OsStrExt;
        let mut wide: Vec<u16> = path.as_os_str().encode_wide().collect();
        if wide.contains(&0) { return Err("NUL in library path".into()); } wide.push(0);
        LoadLibraryW(wide.as_ptr())
    };
    #[cfg(unix)] let module = {
        use std::os::unix::ffi::OsStrExt;
        let path = CString::new(path.as_os_str().as_bytes()).map_err(|e| e.to_string())?;
        dlopen(path.as_ptr(), 2) // RTLD_NOW | RTLD_LOCAL
    };
    if module.is_null() { Err(format!("Cannot load native library: {}", path.display())) } else { Ok(module) }
}
unsafe fn symbol(module: *mut c_void, name: &str) -> Result<*mut c_void> {
    let text = CString::new(name).map_err(|e| e.to_string())?;
    #[cfg(windows)] let address = GetProcAddress(module, text.as_ptr());
    #[cfg(unix)] let address = dlsym(module, text.as_ptr());
    if address.is_null() { Err(format!("Missing export: {name}")) } else { Ok(address) }
}
fn len(text: &str) -> Result<i32> { i32::try_from(text.len()).map_err(|_| "UTF-8 input too long".into()) }
struct Api {
    create: raw::Create, registry_create: raw::RegistryCreate, register: raw::Register,
    compile: raw::Compile, registry_release: raw::Release, set: raw::Set,
    evaluate: raw::Evaluate, release: raw::Release, error: raw::Error,
}
impl Api {
    fn check(&self, status: i32) -> Result<()> {
        if status == 0 { return Ok(()); }
        unsafe {
            let count = (self.error)(std::ptr::null_mut(), 0);
            if count <= 0 { return Err("Native error unavailable".into()); }
            let mut bytes = vec![0; count as usize];
            (self.error)(bytes.as_mut_ptr(), count); bytes.pop();
            Err(String::from_utf8_lossy(&bytes).into_owned())
        }
    }
}
/// Handles are deliberately !Send and !Sync. Each worker loads its own Library and contexts.
#[derive(Clone)]
pub struct Library(Rc<Api>);
impl Library {
    pub fn load(path: impl AsRef<Path>) -> Result<Self> {
        unsafe {
            let path = path.as_ref().canonicalize().map_err(|e| e.to_string())?;
            let module = open(&path)?;
            // Native AOT does not support unloading; never call FreeLibrary/dlclose.
            macro_rules! bind { ($name:literal, $ty:ty) => { std::mem::transmute::<*mut c_void, $ty>(symbol(module, $name)?) }; }
            let version = bind!("fb_abi_version", raw::Version);
            if version() != 1 { return Err("Unsupported FormulaBuilder ABI".into()); }
            Ok(Self(Rc::new(Api {
                create: bind!("fb_create_json", raw::Create), registry_create: bind!("fb_registry_create", raw::RegistryCreate),
                register: bind!("fb_register_formulas", raw::Register), compile: bind!("fb_compile", raw::Compile),
                registry_release: bind!("fb_registry_release", raw::Release), set: bind!("fb_set_value", raw::Set),
                evaluate: bind!("fb_evaluate_value", raw::Evaluate), release: bind!("fb_release", raw::Release), error: bind!("fb_last_error", raw::Error),
            })))
        }
    }
    pub fn create_json(&self, json: &str) -> Result<Formula> {
        let mut handle = 0;
        self.0.check(unsafe { (self.0.create)(json.as_ptr(), len(json)?, &mut handle) })?;
        Ok(Formula { api: self.0.clone(), handle })
    }
    pub fn create_registry(&self) -> Result<Registry> {
        let mut handle = 0; self.0.check(unsafe { (self.0.registry_create)(&mut handle) })?;
        Ok(Registry { api: self.0.clone(), handle })
    }
}
pub struct Formula { api: Rc<Api>, handle: i64 }
impl Formula {
    pub fn set(&mut self, name: &str, value: Value) -> Result<()> { self.api.check(unsafe { (self.api.set)(self.handle, name.as_ptr(), len(name)?, &value) }) }
    pub fn evaluate(&mut self) -> Result<Value> {
        let mut value = Value::default(); self.api.check(unsafe { (self.api.evaluate)(self.handle, &mut value) })?; Ok(value)
    }
}
impl Drop for Formula { fn drop(&mut self) { unsafe { (self.api.release)(self.handle); } } }
pub struct Registry { api: Rc<Api>, handle: i64 }
impl Registry {
    pub fn register(&mut self, format: &str, document: &str) -> Result<()> {
        self.api.check(unsafe { (self.api.register)(self.handle, format.as_ptr(), len(format)?, document.as_ptr(), len(document)?) })
    }
    pub fn compile(&self, namespace: &str, name: &str) -> Result<Formula> {
        let mut handle = 0;
        self.api.check(unsafe { (self.api.compile)(self.handle, namespace.as_ptr(), len(namespace)?, name.as_ptr(), len(name)?, &mut handle) })?;
        Ok(Formula { api: self.api.clone(), handle })
    }
}
impl Drop for Registry { fn drop(&mut self) { unsafe { (self.api.registry_release)(self.handle); } } }
