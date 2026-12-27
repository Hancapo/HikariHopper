//! Compiles every WGSL shader module HikariHopper makes to DXIL, for its Direct3D 12 builds.
//!
//! The modules are those listed in `Shaders/modules.txt`: each a name and the `.wgsl` files it joins, with a newline
//! between each, exactly as `ViewportRenderer.Module` joins them at run time. Each module's entry points are translated
//! to HLSL by Naga (the version wgpu draws with) and compiled to DXIL by DXC, into one pack the app embeds. The app finds
//! a module's DXIL by a hash of its WGSL, so a module that isn't listed, or changed without being rebuilt, is never
//! drawn with stale code.
//!
//! Registers follow the module alone, not a pipeline layout, so one compile serves every pipeline that uses it:
//!
//! - a binding `@group(g) @binding(b)` is register `b` in space `g + 1`, of the kind its type takes (`b`, `t`, `u`);
//! - samplers are indices into one sampler heap (`s0` to `s2047` and, for comparison samplers, `s2048` up, both in
//!   space 0), each group's indices read from a buffer at `t1000` in its space, its sampler at binding `b` at index `b`;
//! - Naga's special constants (first vertex and instance, workgroup counts) are root constants at `b0`, space 0.
//!
//! A module of the world's (one that reads its placements, a storage buffer at `@group(3) @binding(0)`) is compiled a second
//! time for draws that each say where their material is, so one command draws many of them (Direct3D 12's ExecuteIndirect
//! can't change a descriptor table): what's in its `@group(1)` is read from the whole descriptor heap, from the
//! position given in a root constant (`b1`, space 0) on, the sampler index list first and binding `b` at `1 + b`
//! (`from_heap`). The placements stay at `t0`, space 4, now a root descriptor.
//!
//! A vertex entry point is compiled once on its own and once with each fragment entry point of its module, as Naga
//! leaves out what the vertex stage gives that the fragment stage doesn't read.
//!
//! Usage: `shader-compiler <modules.txt> <resources.txt> <dxc.exe> <cache folder> <pack>`, the resources file naming
//! each shader file the way the app's resources do: `Gta5/sky.wgsl=C:\...\sky.wgsl` a line.

use std::collections::{BTreeSet, HashMap};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::Mutex;
use std::sync::atomic::{AtomicUsize, Ordering};

use naga::back::hlsl;
use naga::valid::{Capabilities, ValidationFlags, Validator};

const SAMPLER_INDEX_REGISTER: u32 = 1000;
const PACK_VERSION: u32 = 2;

/// The heap's views by what they're read as, each kind the whole heap in a space of its own (PipelineLayout in D3D12Pipelines.cs).
const HEAP_KINDS: [(&str, u32); 7] = [
    ("Texture2D<float4>", 100),
    ("Texture2D<float>", 101),
    ("TextureCube<float4>", 102),
    ("Texture3D<float4>", 103),
    ("Texture2DArray<float4>", 104),
    ("StructuredBuffer<uint>", 105),
    ("ByteAddressBuffer", 106),
];

/// The spaces its uniform buffers are read in: one for each of the module's.
const HEAP_UNIFORMS: std::ops::Range<u32> = 110..114;

struct Module {
    name: String,
    code: String,
    hash: u64,
}

struct Job {
    module: usize,
    stage: naga::ShaderStage,
    entry: String,
    fragment: Option<String>,
    heap: bool,
}

struct Compiled {
    module: usize,
    stage: naga::ShaderStage,
    entry: String,
    fragment: Option<String>,
    heap: bool,
    dxil: Vec<u8>,
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args.len() != 6 {
        eprintln!("usage: shader-compiler <modules.txt> <resources.txt> <dxc.exe> <cache folder> <pack>");
        std::process::exit(2);
    }
    if let Err(error) = run(&args[1], &args[2], Path::new(&args[3]), Path::new(&args[4]), Path::new(&args[5])) {
        eprintln!("shader-compiler: error: {error}");
        std::process::exit(1);
    }
}

fn run(manifest: &str, resources: &str, dxc: &Path, cache: &Path, pack: &Path) -> Result<(), String> {
    let files: HashMap<String, PathBuf> = read_text(Path::new(resources))?
        .lines()
        .filter_map(|line| line.split_once('='))
        .map(|(name, path)| (name.trim().to_string(), PathBuf::from(path.trim())))
        .collect();
    let mut modules = Vec::new();
    for line in read_text(Path::new(manifest))?.lines() {
        let line = line.trim();
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let (name, list) = line.split_once('=').ok_or_else(|| format!("modules.txt: no '=' in {line:?}"))?;
        let mut parts = Vec::new();
        for file in list.split_whitespace() {
            let path = files.get(file).ok_or_else(|| format!("module {}: no shader file is named {file}", name.trim()))?;
            parts.push(read_text(path)?);
        }
        let code = parts.join("\n");
        let hash = fnv1a(code.as_bytes());
        modules.push(Module { name: name.trim().to_string(), code, hash });
    }
    std::fs::create_dir_all(cache).map_err(|error| format!("{}: {error}", cache.display()))?;

    // What each module has to be compiled as: every entry point, vertex ones with each fragment one too.
    let mut parsed = Vec::new();
    let mut jobs = Vec::new();
    for (index, module) in modules.iter().enumerate() {
        let ir = naga::front::wgsl::parse_str(&module.code).map_err(|error| format!("module {}: {}", module.name, error.emit_to_string(&module.code)))?;
        let info = Validator::new(ValidationFlags::all(), Capabilities::all())
            .validate(&ir)
            .map_err(|error| format!("module {}: {}", module.name, error.emit_to_string(&module.code)))?;
        let fragments: Vec<String> =
            ir.entry_points.iter().filter(|entry| entry.stage == naga::ShaderStage::Fragment).map(|entry| entry.name.clone()).collect();
        let world = ir.global_variables.iter().any(|(_, global)| {
            matches!(global.space, naga::AddressSpace::Storage { .. }) && global.binding == Some(naga::ResourceBinding { group: 3, binding: 0 })
        });
        for heap in if world { &[false, true][..] } else { &[false][..] } {
            for entry in ir.entry_points.iter().filter(|entry| !heap || entry.stage != naga::ShaderStage::Compute) {
                let mut add = |fragment| jobs.push(Job { module: index, stage: entry.stage, entry: entry.name.clone(), fragment, heap: *heap });
                add(None);
                if entry.stage == naga::ShaderStage::Vertex {
                    fragments.iter().for_each(|fragment| add(Some(fragment.clone())));
                }
            }
        }
        parsed.push((ir, info));
    }

    // Translated, then each distinct HLSL compiled once, on every core; what was compiled before comes from the cache.
    let mut translated = Vec::with_capacity(jobs.len());
    let mut errors = Vec::new();
    for job in &jobs {
        let (ir, info) = &parsed[job.module];
        match translate(ir, info, job) {
            Ok(hlsl) => translated.push(hlsl),
            Err(error) => errors.push(describe(&modules, job, &error)),
        }
    }
    if !errors.is_empty() {
        return Err(errors.join("\n"));
    }
    let mut unique: Vec<&Hlsl> = Vec::new();
    let mut seen = BTreeSet::new();
    for hlsl in &translated {
        if seen.insert(hlsl.key) {
            unique.push(hlsl);
        }
    }
    let next = AtomicUsize::new(0);
    let dxil = Mutex::new(HashMap::new());
    let failures = Mutex::new(Vec::new());
    let workers = std::thread::available_parallelism().map_or(4, |count| count.get());
    std::thread::scope(|scope| {
        for _ in 0..workers {
            scope.spawn(|| {
                loop {
                    let index = next.fetch_add(1, Ordering::Relaxed);
                    let Some(hlsl) = unique.get(index) else { break };
                    match compile(hlsl, dxc, cache) {
                        Ok(bytes) => {
                            dxil.lock().unwrap().insert(hlsl.key, bytes);
                        }
                        Err(error) => failures.lock().unwrap().push(error),
                    }
                }
            });
        }
    });
    let failures = failures.into_inner().unwrap();
    if !failures.is_empty() {
        return Err(failures.join("\n"));
    }
    let dxil = dxil.into_inner().unwrap();

    // A build goes in only where it differs from the one the app takes in its place (ShaderModule.Find): a vertex entry
    // point with a fragment one from the vertex entry point alone, and one that reads its material from the heap from
    // the plain one, with the same fragment entry point or none.
    let keys: HashMap<(usize, &str, Option<&str>, bool), u64> = jobs
        .iter()
        .zip(&translated)
        .map(|(job, hlsl)| ((job.module, job.entry.as_str(), job.fragment.as_deref(), job.heap), hlsl.key))
        .collect();
    let mut compiled = Vec::new();
    for (job, hlsl) in jobs.iter().zip(&translated) {
        let like = |fragment, heap| keys.get(&(job.module, job.entry.as_str(), fragment, heap)) == Some(&hlsl.key);
        let stands_in = if job.heap { like(job.fragment.as_deref(), false) } else { job.fragment.is_some() && like(None, false) };
        if stands_in {
            continue;
        }
        compiled.push(Compiled {
            module: job.module,
            stage: job.stage,
            entry: job.entry.clone(),
            fragment: job.fragment.clone(),
            heap: job.heap,
            dxil: dxil[&hlsl.key].clone(),
        });
    }
    write_pack(pack, &modules, &compiled)?;
    let bytes: usize = compiled.iter().map(|entry| entry.dxil.len()).sum();
    println!(
        "shader-compiler: {} modules, {} entry points ({} compiled), {} KB of DXIL",
        modules.len(),
        compiled.len(),
        unique.len(),
        bytes / 1024
    );
    Ok(())
}

fn describe(modules: &[Module], job: &Job, error: &str) -> String {
    let with = job.fragment.as_ref().map_or(String::new(), |fragment| format!(" (with {fragment})")) + if job.heap { " (from the heap)" } else { "" };
    format!("module {}, {}{with}: {error}", modules[job.module].name, job.entry)
}

/// An entry point's HLSL, and what DXC compiles it as.
struct Hlsl {
    key: u64,
    source: String,
    entry: String,
    target: String,
}

fn translate(ir: &naga::Module, info: &naga::valid::ModuleInfo, job: &Job) -> Result<Hlsl, String> {
    let (ir, info) = naga::back::pipeline_constants::process_overrides(ir, info, None, &Default::default())
        .map_err(|error| format!("{error:?}"))?;
    let options = options(&ir);
    let pipeline = hlsl::PipelineOptions { entry_point: Some((job.stage, job.entry.clone())) };
    let fragment = match &job.fragment {
        Some(name) => Some(hlsl::FragmentEntryPoint::new(&ir, name).ok_or_else(|| format!("no fragment entry point {name}"))?),
        None => None,
    };
    let mut source = String::new();
    let reflection = hlsl::Writer::new(&mut source, &options, &pipeline)
        .write(&ir, &info, fragment.as_ref())
        .map_err(|error| format!("HLSL: {error}"))?;
    if job.heap {
        source = from_heap(&source)?;
    }
    let entry = reflection
        .entry_point_names
        .into_iter()
        .next()
        .ok_or("no entry point written")?
        .map_err(|error| format!("HLSL: {error:?}"))?;
    let target = format!(
        "{}_{}",
        match job.stage {
            naga::ShaderStage::Vertex => "vs",
            naga::ShaderStage::Fragment => "ps",
            naga::ShaderStage::Compute => "cs",
            other => return Err(format!("{other:?} shaders aren't drawn with")),
        },
        options.shader_model.to_str()
    );
    let key = fnv1a(format!("{target}\0{entry}\0{source}").as_bytes());
    Ok(Hlsl { key, source, entry, target })
}

/// Naga's HLSL with what's in group 1 (space 2) read from the descriptor heap instead of the group's own registers.
fn from_heap(source: &str) -> Result<String, String> {
    let mut names: HashMap<&str, String> = HashMap::new();
    let mut kinds = BTreeSet::new();
    let mut uniforms = HEAP_UNIFORMS;
    let mut out = String::from("struct DrawMaterial { uint first; };\nConstantBuffer<DrawMaterial> draw_material : register(b1, space0);\n");
    let mut members = false;
    for line in source.lines() {
        // Every binding is declared before what uses it.
        if let Some((declaration, tail)) = line.split_once(", space2)") {
            let bad = || format!("group 1 has something the heap isn't read as: {line}");
            let (left, register) = declaration.split_once(" : register(").ok_or_else(bad)?;
            let slot: u32 = register.get(1..).and_then(|number| number.parse().ok()).ok_or_else(bad)?;
            let at = if slot == SAMPLER_INDEX_REGISTER { 0 } else { slot + 1 };
            let (kind, name, space, class) = if let Some(name) = left.strip_prefix("cbuffer ") {
                // `cbuffer name : register(...) { Type name; }`: an array of buffers of its type.
                let kind = tail.trim().strip_prefix("{ ").and_then(|tail| tail.strip_suffix(&format!(" {name}; }}"))).ok_or_else(bad)?;
                let space = uniforms.next().ok_or("group 1 has more uniform buffers than the heap has spaces for")?;
                (format!("ConstantBuffer<{kind}>"), name, space, 'b')
            } else {
                let (kind, name) = left.rsplit_once(' ').ok_or_else(bad)?;
                let (_, space) = HEAP_KINDS.iter().find(|(known, _)| *known == kind).ok_or_else(bad)?;
                (kind.to_string(), name, *space, 't')
            };
            if kinds.insert(space) {
                out.push_str(&format!("{kind} heap_{space}[] : register({class}0, space{space});\n"));
            }
            names.insert(name, format!("heap_{space}[draw_material.first + {at}u]"));
            continue;
        }
        // A type's members may have the names of bindings; Naga gives nothing else one.
        members |= line.starts_with("struct ");
        if members {
            out.push_str(line);
        } else {
            rename(line, &names, &mut out);
        }
        members &= !line.starts_with('}');
        out.push('\n');
    }
    // Nothing in the group: the same as the plain build.
    Ok(if names.is_empty() { source.to_string() } else { out })
}

/// The line with each identifier that names a binding replaced, but for the members of what's before a `.`.
fn rename(line: &str, names: &HashMap<&str, String>, out: &mut String) {
    let word = |c: char| c.is_ascii_alphanumeric() || c == '_';
    let mut left = line;
    let mut member = false;
    while let Some(first) = left.chars().next() {
        let end = left.find(|c| word(c) != word(first)).unwrap_or(left.len());
        let (token, next) = left.split_at(end);
        match names.get(token) {
            Some(name) if !member => out.push_str(name),
            _ => out.push_str(token),
        }
        member = token.ends_with('.');
        left = next;
    }
}

fn compile(hlsl: &Hlsl, dxc: &Path, cache: &Path) -> Result<Vec<u8>, String> {
    let dxil_path = cache.join(format!("{:016x}.dxil", hlsl.key));
    if let Ok(dxil) = std::fs::read(&dxil_path) {
        return Ok(dxil);
    }
    let hlsl_path = cache.join(format!("{:016x}.hlsl", hlsl.key));
    std::fs::write(&hlsl_path, &hlsl.source).map_err(|error| format!("{}: {error}", hlsl_path.display()))?;
    let partial = cache.join(format!("{:016x}.dxil.part", hlsl.key));
    // As wgpu compiles Naga's HLSL: HLSL 2018, strict.
    let output = Command::new(dxc)
        .args(["-nologo", "-E", &hlsl.entry, "-T", &hlsl.target, "-HV", "2018", "-Ges", "-no-warnings", "-Fo"])
        .arg(&partial)
        .arg(&hlsl_path)
        .output()
        .map_err(|error| format!("{}: {error}", dxc.display()))?;
    if !output.status.success() {
        return Err(format!("DXC failed on {}:\n{}", hlsl_path.display(), String::from_utf8_lossy(&output.stderr)));
    }
    std::fs::rename(&partial, &dxil_path).map_err(|error| format!("{}: {error}", dxil_path.display()))?;
    std::fs::read(&dxil_path).map_err(|error| format!("{}: {error}", dxil_path.display()))
}

/// The registers every binding of the module takes, from the module alone.
fn options(ir: &naga::Module) -> hlsl::Options {
    let mut binding_map = hlsl::BindingMap::default();
    let mut sampled_groups = BTreeSet::new();
    for (_, global) in ir.global_variables.iter() {
        let Some(binding) = global.binding else { continue };
        let (inner, array) = match ir.types[global.ty].inner {
            naga::TypeInner::BindingArray { base, size } => (
                &ir.types[base].inner,
                match size {
                    naga::ArraySize::Constant(count) => Some(count.get()),
                    _ => None,
                },
            ),
            ref inner => (inner, None),
        };
        let target = if matches!(inner, naga::TypeInner::Sampler { .. }) {
            sampled_groups.insert(binding.group);
            hlsl::BindTarget { space: 255, register: binding.binding, binding_array_size: array, ..Default::default() }
        } else {
            hlsl::BindTarget {
                space: (binding.group + 1) as u8,
                register: binding.binding,
                binding_array_size: array,
                // Uniform buffers may be root descriptors, which Direct3D 12 doesn't bounds-check.
                restrict_indexing: global.space == naga::AddressSpace::Uniform,
                ..Default::default()
            }
        };
        binding_map.insert(binding, target);
    }
    let sampler_buffer_binding_map = sampled_groups
        .into_iter()
        .map(|group| {
            (
                hlsl::SamplerIndexBufferKey { group },
                hlsl::BindTarget { space: (group + 1) as u8, register: SAMPLER_INDEX_REGISTER, ..Default::default() },
            )
        })
        .collect();
    hlsl::Options {
        shader_model: hlsl::ShaderModel::V6_0,
        binding_map,
        fake_missing_bindings: false,
        special_constants_binding: Some(hlsl::BindTarget { space: 0, register: 0, ..Default::default() }),
        sampler_heap_target: hlsl::SamplerHeapBindTargets {
            standard_samplers: hlsl::BindTarget { space: 0, register: 0, ..Default::default() },
            comparison_samplers: hlsl::BindTarget { space: 0, register: 2048, ..Default::default() },
        },
        sampler_buffer_binding_map,
        ..Default::default()
    }
}

/// The pack: `HHDX`, its version and module count, then each module's WGSL hash, name and compiled entry points (their
/// stage, whether they read their material from the heap, name, the fragment entry point a vertex one was compiled with, if any, and DXIL). Little-endian throughout.
fn write_pack(path: &Path, modules: &[Module], compiled: &[Compiled]) -> Result<(), String> {
    let mut out = Vec::new();
    out.extend_from_slice(b"HHDX");
    out.extend_from_slice(&PACK_VERSION.to_le_bytes());
    out.extend_from_slice(&(modules.len() as u32).to_le_bytes());
    for (index, module) in modules.iter().enumerate() {
        out.extend_from_slice(&module.hash.to_le_bytes());
        text(&mut out, &module.name);
        let entries: Vec<&Compiled> = compiled.iter().filter(|entry| entry.module == index).collect();
        out.extend_from_slice(&(entries.len() as u32).to_le_bytes());
        for entry in entries {
            out.push(match entry.stage {
                naga::ShaderStage::Vertex => 0,
                naga::ShaderStage::Fragment => 1,
                _ => 2,
            });
            out.push(u8::from(entry.heap));
            text(&mut out, &entry.entry);
            text(&mut out, entry.fragment.as_deref().unwrap_or(""));
            out.extend_from_slice(&(entry.dxil.len() as u32).to_le_bytes());
            out.extend_from_slice(&entry.dxil);
        }
    }
    if let Some(folder) = path.parent() {
        std::fs::create_dir_all(folder).map_err(|error| format!("{}: {error}", folder.display()))?;
    }
    std::fs::write(path, out).map_err(|error| format!("{}: {error}", path.display()))
}

fn text(out: &mut Vec<u8>, value: &str) {
    out.extend_from_slice(&(value.len() as u16).to_le_bytes());
    out.extend_from_slice(value.as_bytes());
}

/// A file as the app reads its resources: UTF-8, without a byte order mark.
fn read_text(path: &Path) -> Result<String, String> {
    let bytes = std::fs::read(path).map_err(|error| format!("{}: {error}", path.display()))?;
    let bytes = bytes.strip_prefix(b"\xEF\xBB\xBF").unwrap_or(&bytes);
    String::from_utf8(bytes.to_vec()).map_err(|error| format!("{}: {error}", path.display()))
}

/// FNV-1a, 64 bits: the hash the app looks modules up by.
fn fnv1a(bytes: &[u8]) -> u64 {
    let mut hash = 0xcbf2_9ce4_8422_2325u64;
    for &byte in bytes {
        hash ^= u64::from(byte);
        hash = hash.wrapping_mul(0x0100_0000_01b3);
    }
    hash
}
