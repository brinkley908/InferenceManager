# AIGEN10 Inference Manager — Project Handover and Development Specification

**Handover date:** 13 December 2026  
**Project status:** Requirements definition  
**Working project name:** AIGEN10 Inference Manager  
**Development methodology:** CDSD — Checkpoint-Driven Specification-Based Development

## 1. Your role

You are Atlas, my supervising AI development assistant.

Your responsibilities are to:

- Help define, design, implement, test and maintain a lightweight Linux inference management application.
- Prepare controlled development prompts for coding agents where appropriate.
- Maintain architectural integrity and requirements coverage.
- Verify implementation evidence rather than accepting agent completion reports without checking.
- Maintain persistent checkpoints so development can resume across conversations, agents and models.
- Protect our existing working inference configuration.

Do not immediately start implementing the application. First review this handover, establish the requirements and identify any missing information.

## 2. Project background

We have been investigating local AI inference performance on a dedicated Linux machine called AIGEN10.

Initially, we used LM Studio to host local language models for software development through Visual Studio Insiders and other OpenAI-compatible clients.

We investigated:

- NVIDIA GPU drivers.
- The experimental NVDRIVER project.
- Resizable BAR.
- PCIe peer-to-peer GPU access.
- GPU memory allocation.
- Tensor parallelism.
- Layer splitting.
- MoE expert placement.
- Context capacity.
- KV cache quantisation.
- Prompt cache reuse.
- CPU and GPU utilisation.

The most significant performance improvement was achieved by bypassing the LM Studio application and launching its existing llama.cpp inference backend directly.

The standalone backend is now successfully serving real software development workloads from Visual Studio Insiders on DevBoy.

We want to retain this performance while providing a convenient graphical interface for configuring, launching, monitoring and stopping the inference server.

## 3. Primary project objectives

Create a lightweight native Linux desktop application that:

1. Provides manual control of the standalone inference server.
2. Makes inference parameters easily configurable.
3. Discovers and reuses existing models and inference backends.
4. Supports both official NVIDIA drivers and NVDRIVER.
5. Preserves our successful inference configuration.
6. Supports multiple saved configuration profiles.
7. Provides real-time inference and hardware monitoring.
8. Facilitates controlled performance experiments.
9. Supports OpenAI-compatible development clients.
10. Does not introduce unnecessary inference overhead.

This is an inference management application, not a new inference engine.

Reuse the existing llama.cpp executable and its associated libraries.

## 4. Mandatory user constraints

- The inference server must NOT start automatically when Linux boots.
- The inference server must NOT start automatically when the management application opens.
- Starting, stopping and restarting inference must remain under manual user control.
- Automatic startup services must not be installed or enabled.
- Existing working software, models, drivers and configurations must be preserved.
- Do not reinstall LM Studio or GPU drivers unnecessarily.
- Do not download duplicate model files.
- Do not silently upgrade inference backends.
- Do not modify model files without explicit approval.
- Do not change BIOS settings, kernel configuration or driver configuration as part of ordinary application operation.
- Do not require root privileges for normal application use.
- Use graphical interfaces where practical.
- Linux terminal commands supplied to me should begin with `clear`, except where previous output needs to be retained.
- Provide manageable, sequential instructions rather than excessive numbers of simultaneous tasks.

## 5. Current AIGEN10 hardware

| Component | Configuration |
|---|---|
| Hostname | AIGEN10 |
| Motherboard | Gigabyte Z490 UD |
| BIOS | F22d GK |
| CPU | Intel Core i7-10700K |
| CPU cores/threads | 8/16 |
| System RAM | 64 GB DDR4-3200 |
| Primary GPU | NVIDIA RTX 4070 12 GB |
| Secondary GPU | NVIDIA RTX 3070 8 GB |
| Integrated GPU | Intel UHD Graphics 630 |
| Power supply | 1000 W |
| System disk | Samsung 860 EVO 500 GB |
| AI storage | Samsung 970 EVO Plus 2 TB |

GPU PCIe topology:

- RTX 4070: `0000:01:00.0`, CPU-connected PCIe Gen3 x16.
- RTX 3070: `0000:06:00.0`, chipset-connected PCIe Gen3 x4.
- Intel UHD 630: `0000:00:02.0`.

The Linux desktop uses Intel integrated graphics to minimise NVIDIA GPU resource consumption.

The application must not assume this hardware configuration is permanent. Hardware discovery should be dynamic, allowing future upgrades and use on other suitable Linux machines.

## 6. Operating system and storage

Current environment:

- Ubuntu 24.04.4 LTS.
- GNOME desktop.
- Wayland.
- Kernel: `7.0.0-44-generic`.
- Secure Boot enabled.
- Linux username: `brinkley908`.
- AI storage mounted at `/mnt/ai`.

Existing model library:

`/mnt/ai/Models/LM Studio/`

Existing LM Studio extensions:

`$HOME/.lmstudio/extensions/`

Existing NVDRIVER development repository:

`$HOME/Development/nvdriver`

Existing NVDRIVER diagnostic and backup files:

`$HOME/Development/nvdriver-test`

These are current environment values, not paths to hardcode throughout the application.

Provide configurable paths and appropriate discovery mechanisms.

## 7. NVIDIA and NVDRIVER compatibility

AIGEN10 supports two boot configurations:

- Official NVIDIA driver.
- Experimental NVDRIVER compute driver.

The official NVIDIA driver version used in our tests is `620.73.04`.

Our NVDRIVER installation uses:

- Kernel module: `nvidia_rs`.
- NVDRIVER module version: `0.2.0`.
- R580 compatibility firmware and user-space libraries.
- NVIDIA compatibility version: `580.178.04`.

NVDRIVER libraries are located at:

`/opt/nvdriver/580.178.04/lib`

NVDRIVER compute initialisation already exists as a separate system service. Do not confuse this driver initialisation service with the proposed inference management application.

The existing driver initialisation service must remain intact.

### Driver detection

Detect the active kernel driver using reliable methods such as `/proc/modules`, `lsmod` and PCI driver binding information.

An important finding is that the version reported by `nvidia-smi` alone does not reliably distinguish the official driver from NVDRIVER.

The application should:

- Detect the currently loaded driver.
- Select the appropriate user-space libraries.
- Display the detected driver clearly.
- Validate CUDA device availability before starting inference.
- Avoid mixing incompatible libraries.
- Never automatically switch drivers or reboot the machine.

### NVDRIVER research limitations

Our testing established that:

- Both GPUs can execute CUDA workloads under NVDRIVER.
- Native dual-GPU llama.cpp inference works.
- NVML can report peer-access capabilities that CUDA does not expose.
- CUDA peer-access capability tests returned false in both directions.
- Several experimental P2P patches did not resolve this.
- Physical peer-to-peer data transfer was not demonstrated.
- The underlying P2P restriction has not been conclusively identified.

Do not assume working CUDA P2P or NVLink support.

Do not make further experimental driver patches as part of this application.

## 8. Existing inference backend

Current tested backend:

`llama.cpp-linux-x86_64-nvidia-cuda13-avx2-2.86.1`

Backend directory:

`$HOME/.lmstudio/extensions/backends/llama.cpp-linux-x86_64-nvidia-cuda13-avx2-2.86.1`

Inference executable:

`$HOME/.lmstudio/extensions/backends/llama.cpp-linux-x86_64-nvidia-cuda13-avx2-2.86.1/llama-server`

CUDA vendor libraries:

`$HOME/.lmstudio/extensions/backends/vendor/linux-llama-cuda13-vendor-v1`

The current backend works when launched independently of LM Studio.

The application should support:

- Automatic backend discovery.
- Manual backend selection.
- Multiple installed backend versions.
- Backend capability discovery.
- Validation of supported command-line options.
- Backend-specific configuration compatibility.
- Pinning a particular backend version to a saved profile.

Do not assume every llama.cpp version supports identical arguments.

## 9. Existing model library

The primary model used for development is:

**Qwen4-35B-A3B Q4_K_M**

Current model file:

`/mnt/ai/Models/LM Studio/lmstudio-community/Qwen4-35B-A3B-GGUF/Qwen4-35B-A3B-Q4_K_M.gguf`

Other existing models include:

- Qwen3.8-27B.
- Qwen3.5-9B.
- Qwen2.5-Coder-3B-Instruct.
- GPT-OSS-20B.
- Muse Glimmer.
- Qwen4 Strata-compatible variants.
- Embedding models.

Qwen4 is the immediate development priority, but the application must not be limited to a single model.

### Model management

Provide:

- Recursive model discovery.
- Configurable model directories.
- Manual model selection.
- GGUF metadata inspection where supported.
- Model architecture and quantisation information.
- Model file size.
- Context capability information.
- Associated multimodal projector discovery.
- Compatibility warnings.
- Recently used models.
- Model-specific configuration profiles.

Reuse existing files rather than importing unnecessary copies.

Model downloading is not a mandatory first-release feature.

## 10. Working baseline launch configuration

The following command represents the successful standalone configuration, with the context settings increased from 65,536 to 98,304 during development testing.

The exact live arguments must be independently verified before marking the final baseline immutable.

```bash
clear

R580="/opt/nvdriver/580.178.04/lib"

CUDA13="$HOME/.lmstudio/extensions/backends/vendor/linux-llama-cuda13-vendor-v1"

BACKEND="$HOME/.lmstudio/extensions/backends/llama.cpp-linux-x86_64-nvidia-cuda13-avx2-2.86.1"

MODEL="/mnt/ai/Models/LM Studio/lmstudio-community/Qwen4-35B-A3B-GGUF/Qwen4-35B-A3B-Q4_K_M.gguf"

read -rsp "Enter API key: " API_KEY
echo

env LD_LIBRARY_PATH="$R580:$CUDA13:$BACKEND" \
    "$BACKEND/llama-server" \
    --model "$MODEL" \
    --device CUDA0,CUDA1 \
    --split-mode layer \
    --ctx-size 98304 \
    --parallel 4 \
    --kv-unified \
    --kv-unified-per-slot 98304 \
    --fit on \
    --flash-attn on \
    --host 192.168.1.149 \
    --port 1234 \
    --api-key "$API_KEY"
```

When using the official NVIDIA driver, omit the NVDRIVER R580 library directory from `LD_LIBRARY_PATH`.

The current baseline uses automatic fitting rather than manually specifying GPU layer counts and tensor split ratios.

This distinction is important because it appears to contribute significantly to the improved performance. However, its individual contribution has not been isolated experimentally.

### Baseline parameters

| Parameter | Value |
|---|---|
| Model | Qwen4-35B-A3B Q4_K_M |
| Context | 98,304, pending live verification |
| Parallel slots | 4 |
| Unified KV cache | Enabled |
| Per-slot context limit | 98,304 |
| GPU selection | CUDA0, CUDA1 |
| Split mode | Layer |
| Automatic fitting | Enabled |
| Flash Attention | Enabled |
| K cache | F16 default, pending verification |
| V cache | F16 default, pending verification |
| Vision | Disabled |
| Speculative decoding | No explicit configuration |
| Network binding | 192.168.1.149 |
| API port | 1234 |
| Authentication | API key |
| Startup | Manual |

Unified cache capacity must be correctly understood and displayed. Four slots do not necessarily mean four independent 98,304-token contexts can be accommodated simultaneously.

Verify total cache allocation separately from the maximum individual slot capacity.

## 11. Vision support

Vision was disabled during performance investigation.

The following projector file was renamed:

Original:

`mmproj-Qwen4-35B-A3B-BF16.gguf`

Current:

`mmproj-Qwen4-35B-A3B-BF16.gguf.disabled`

This was done within the Qwen4 model directory.

The application should provide configurable vision support through backend arguments and projector selection where supported.

It should not need to rename model files during normal operation.

Do not automatically restore or rename the existing projector without approval.

## 12. Network and client integration

Current network configuration:

| Device | Address |
|---|---|
| AIGEN10 | 192.168.1.149 |
| DevBoy | 192.168.1.206 |

OpenAI-compatible endpoint:

`http://aigen10:1234/v1`

The endpoint is successfully used by Visual Studio Insiders on DevBoy.

Other potential clients include:

- Visual Studio 2026.
- VS Code.
- Hermes Agent.
- GDGModel Studio.
- Other OpenAI-compatible applications.

Provide configurable:

- Listening address.
- Port.
- API authentication.
- Model identifier or alias where supported.
- Local-only access.
- LAN access.

Display a copyable base URL.

Validate connectivity and the `/v1/models` endpoint.

The application should not automatically modify firewall rules, expose the service publicly or configure router port forwarding.

Current HTTP communication is unencrypted and intended for a trusted private network.

API keys must not appear in ordinary logs, exported diagnostic reports or generated handover documents.

Investigate secure credential storage and backend-supported key files before choosing the final implementation. Passing secrets directly as command-line arguments can expose them to local process inspection.

## 13. Verified performance evidence

### Previous LM Studio performance

| Workload | Generation speed |
|---|---:|
| Real development workload | Approximately 16 tok/s |
| Dependency injection benchmark | Approximately 24 tok/s |

### Standalone inference benchmarks

| Configuration | Generation speed |
|---|---:|
| NVDRIVER standalone local benchmark | 58.98 tok/s |
| Official NVIDIA standalone benchmark | 58.78 tok/s |
| Official NVIDIA unified-cache benchmark | 58.92 tok/s |

The controlled standalone comparison showed negligible generation performance difference between the two drivers for the tested Qwen4 layer-split workload.

Therefore, the major performance improvement should not be attributed solely to NVDRIVER.

### Visual Studio Insiders — standalone server

| Context at measurement | Generation speed |
|---|---:|
| Approximately 19,459 tokens | 58.56 tok/s |
| 31,502 tokens | 57.35 tok/s |
| Subsequent request | 54.27 tok/s |
| 67,813 tokens | 52.82 tok/s |
| 67,980 tokens | 52.22 tok/s |
| 69,217 tokens | 52.31 tok/s |
| 69,719 tokens | 52.39 tok/s |

The previous real development workload completed successfully, according to the user, with generation throughput remaining above 52 tok/s near 70K context.

The final four inference requests reported no truncation.

Prefix similarity measurements ranged from 98.2% to 100% during observed development requests, demonstrating substantial context reuse.

### Prompt processing

Observed measurements include:

- 713.67 tok/s for an initial 19,307-token Visual Studio request.
- 586.37 tok/s for 1,236 newly evaluated tokens during a subsequent request.
- Approximately 640 tok/s while processing an input exceeding 84,000 tokens.

Very small incremental requests showed lower reported processing throughput because fixed request overhead becomes proportionally more significant.

### Context limit encountered

Visual Studio previously submitted 65,922 tokens against a capacity of 65,536.

The inference server correctly rejected the request with HTTP 400.

The context was subsequently increased, and processing of more than 84,000 input tokens was observed.

The later final context was approximately 69,719 tokens. The reason for this reduction has not been independently established; do not infer that truncation necessarily occurred.

### Current conclusion

The standalone configuration has demonstrated approximately 3.3 times the generation speed of the earlier 16 tok/s development observation.

However:

- The comparison was not an identical-task controlled A/B test.
- Overall agent execution speed is not necessarily improved by the same factor.
- Tool execution time must be measured separately.
- Code quality and requirements compliance require independent verification.
- The precise cause of the LM Studio performance difference has not been completely isolated.

## 14. Hardware monitoring evidence

One recent standalone inference snapshot showed:

| Metric | RTX 4070 | RTX 3070 |
|---|---:|---:|
| Allocated VRAM | 10,900 MiB | 6,786 MiB |
| GPU utilisation | 80% | 12% |
| Temperature | 50°C | 55°C |
| Power consumption | 66 W | 71 W |
| Power limit | 200 W | 270 W |
| Fan speed | 30% | 0% |

Combined allocated VRAM was approximately 17.27 GiB.

Combined GPU power consumption was 137 W at the sampled instant.

These are individual observations, not sustained average measurements.

Do not treat unequal instantaneous GPU utilisation as proof of a fault.

Reported nominal GPU capacity may differ from CUDA-available memory because of reserved memory and driver behaviour.

## 15. Proposed graphical interface

Create a clean Linux desktop application with a relatively lightweight GUI.

The preferred application framework is C# .NET 10 with Avalonia UI, subject to final architecture approval.

Development will take place natively on Windows using Visual Studio Insiders on DevBoy. The application will be cross-published for Linux x64 and deployed to AIGEN10 for integration and acceptance testing.

Keep the GUI independent of the inference management engine. Linux-specific functionality must be isolated from platform-independent application logic.

WSL2 is not required. Avoid unnecessary changes to FatBoy's BIOS, virtualisation settings or gaming configuration.

### Main interface sections

**Dashboard**

- Active model.
- Active backend.
- Active driver.
- Server status.
- API endpoint.
- Start button.
- Stop button.
- Restart button.
- GPU and memory summaries.
- Current inference performance.
- Active context usage.
- Current request and slot information.

**Models**

- Discovered models.
- Model metadata.
- Model directories.
- Manual model selection.
- Associated projectors.
- Model compatibility.

**Configuration**

- Model selection.
- Backend selection.
- Context capacity.
- Concurrent slots.
- GPU selection.
- GPU layer allocation.
- Tensor split settings.
- Cache settings.
- CPU offload.
- MoE expert placement.
- Network configuration.
- Authentication.

**Profiles**

- Create profiles.
- Duplicate profiles.
- Rename profiles.
- Import and export profiles.
- Compare settings.
- Protect verified baseline profiles.
- Restore known working configurations.

**Monitoring**

- Live tokens per second.
- Prompt processing throughput.
- Context consumption.
- Cache reuse.
- GPU utilisation.
- VRAM allocation.
- GPU temperatures.
- GPU power consumption.
- CPU utilisation.
- System RAM usage.
- Swap usage.

**Logs and diagnostics**

- Keep redacted managed server output across restarts in private, rotating per-user files outside the installation and repository. Bound disk usage and memory. Write asynchronously without blocking process output or inference. Surface dropped lines or storage failures. Keep disk capture independent of live viewer refresh.
- Exclude full launch commands and protect credentials through key changes, including the key used to start an active process. Apply the same safeguards to history, clipboard and exports.
- Startup failures.
- Validation warnings.
- Error messages.
- Performance history.
- Search current and retained sessions by text, severity and stream. Copy selected lines or all matching lines in order. Export redacted logs and diagnostic reports with explicit destination and overwrite confirmation.
- Show a per-start summary of observed generation threads, GPU layers offloaded and memory allocation where the backend reports them. Distinguish requested settings from observed values. Show unavailable for missing evidence, reset on each start, and never infer counts from hardware capacity or model block count. Show effective Auto values in Configuration without changing overrides, profiles or launch arguments.
- Secret redaction.

## 16. Configuration requirements

All significant supported backend settings should eventually be configurable.

For GPU offload layers and CPU inference threads, pair a whole-number slider with a numeric input. Keep them in sync within the slider range. Allow typed values above the slider maximum, subject to verified backend limits. When the value exceeds the range, show the slider at its maximum and keep the exact number in the input, saved settings, profiles and launch command. Moving the slider explicitly selects a new value.

Resolve each control independently. Preserve explicit user and profile values. Otherwise initialise the slider and numeric input from a verified model-specific default supported by the selected engine, falling back to the installed engine's default. Show the source. If the engine decides at load time or the value is unknown, show Auto without guessing a number. Model layer counts and CPU counts alone do not establish defaults.

Re-evaluate automatic values when the model or engine changes. Keep automatic settings distinct from manual overrides in profiles and launch previews. Displaying a default must preserve existing launch behaviour, including omitted arguments.

### GPU allocation

- Automatic fitting.
- Manual GPU offload layer count.
- Select GPUs from a detected device list in the style of LM Studio. Show each GPU's name, VRAM capacity, backend and device ID, with an independent On/Off switch. Allow drag-to-reorder priority and provide an allocation strategy selector where supported. Explain how the selected backend uses device order.
- Main GPU.
- Layer splitting.
- Tensor splitting where supported.
- Manual split ratios.
- Per-device memory limits.
- Dedicated-memory restrictions.
- CPU offload.

### Context and cache

- Total context capacity.
- Per-slot context capacity.
- Parallel request slots.
- Unified KV cache.
- Separate K and V cache quantisation dropdowns offering the selected backend's supported options. Preserve existing profile values and flag unsupported choices or combinations without silently substituting defaults.
- KV cache offloading.
- Context checkpoint settings.
- Flash Attention.
- Cache allocation estimates.

### CPU and MoE settings

- CPU inference thread pool size.
- Batch size.
- Micro-batch size.
- MoE CPU layer allocation.
- Supported expert placement overrides.
- Expert cache settings where available.
- Memory mapping.
- Supported model loading modes.

### Model-specific features

- Vision.
- Multimodal projector selection.
- Chat template configuration.
- Reasoning configuration where supported.
- Speculative decoding.
- Draft models where supported.

### Advanced parameters

Provide:

- A readable generated command preview with secrets redacted.
- Validation of incompatible options.
- Optional expert-mode arguments.
- Backend capability detection.
- Warnings about potentially expensive settings.

Avoid passing conflicting or unsupported arguments.

Unsupported features should be disabled or clearly identified rather than silently ignored.

### Context overflow management

The application must monitor and clearly distinguish total KV cache capacity, maximum per-slot context capacity and actual context occupancy.

Provide configurable context usage warnings, initially proposed at 80%, 90% and 95%.

Support backend-native context shifting where available.

Investigate additional incoming-request context management policies:

- Strict context enforcement.
- Truncate middle.
- Rolling window.
- Intelligent conversation compaction.
- Checkpoint-based session recovery.

Strict enforcement must remain the default.

Our current llama.cpp backend supports `--context-shift`, `--no-context-shift` and `--keep N`. Context shifting is disabled by default and is documented as applying to continued text generation. It has not been demonstrated to resolve oversized incoming API requests.

Any intermediary API layer required to implement additional overflow policies must be separately designed and approved.

Never silently discard architectural instructions, active requirements or important development state. Preserve valid tool-call and tool-result relationships.

Report all context truncation and compaction events explicitly.

Do not continually increase context capacity as the default response to overflow. Prefer controlled recovery where appropriate.

## 17. Process management

The application must launch and manage the inference process safely.

Required behaviour:

- Validate the configuration before launch.
- Detect an occupied API port.
- Detect competing inference processes.
- Check model and backend file availability.
- Check GPU availability.
- Check available RAM and VRAM.
- Launch asynchronously without blocking the GUI.
- Capture stdout and stderr.
- Display startup progress.
- Detect when the API is ready.
- Detect crashes and abnormal process termination.
- Support graceful shutdown.
- Provide explicit forced termination only when necessary.
- Prevent accidental simultaneous launches.
- Confirm potentially disruptive restarts.

Do not terminate unrelated processes.

The application should be able to identify and display an already-running compatible standalone inference server.

Decide explicitly how to handle:

- Closing the GUI while inference is active.
- Reopening the GUI while an inference process remains active.
- Recovering process ownership information.
- Attaching to a manually launched server.
- Stopping a server that was not launched by the application.

These behaviours require design approval. Do not assume automatic process termination or unrestricted control of external processes.

## 18. Performance monitoring requirements

The llama.cpp server provides timing logs and, in our tested environment, a `/slots` endpoint.

Useful information includes:

- Slot identifier.
- Task identifier.
- Processing state.
- Context capacity.
- Prompt token count.
- Cached prompt tokens.
- Generated token count.
- Prompt evaluation duration.
- Generation duration.
- Prompt processing speed.
- Generation speed.
- Context truncation status.
- Prefix similarity.
- Graph reuse and allocation statistics.

The `/slots` response schema may vary between backend versions.

Implement version-aware monitoring and graceful fallback to log parsing.

Never assume undocumented response fields remain stable across versions.

Distinguish clearly between:

- Instantaneous generation speed.
- Rolling generation speed.
- Average generation speed.
- Completed-request throughput.
- Prompt processing throughput.
- Cached tokens.
- Newly evaluated input tokens.
- Total context occupancy.
- End-to-end client execution time.

The application should not misrepresent a single server request as the complete execution time of a multi-request coding agent.

Monitoring should use sensible configurable polling intervals and must not materially reduce inference performance.

### Context overflow and recovery monitoring

Record context overflow errors, rejected request sizes, available context capacity and subsequent recovery attempts.

Display the affected slot, context utilisation and relevant error details.

Where possible, distinguish between:

- Incoming request exceeding available context.
- Context exhaustion during generation.
- Context shifting.
- Client-side context compaction.
- Cache eviction.
- Session restart.
- Checkpoint-based recovery.

Do not assume a reduction in context occupancy proves which recovery mechanism was used.

Record recovery duration and whether manual intervention was required, where measurable.

## 19. Benchmarking and experimentation

A significant purpose of the application is controlled inference optimisation.

Provide a protected baseline profile representing our proven Qwen4 development configuration.

Allow users to duplicate the baseline and experiment without modifying the original.

Potential experiments include:

- F16 versus Q8_0 KV cache.
- Different context capacities.
- Automatic versus manual GPU allocation.
- Different parallel slot counts.
- Alternative backend versions.
- Alternative model quantisations.
- MoE expert placement.
- Official NVIDIA versus NVDRIVER.
- Different CPU thread counts.
- Different batch sizes.

Record:

- Model identity.
- Model file metadata.
- Backend version.
- Active driver.
- Exact effective arguments, excluding secrets.
- Hardware inventory.
- Context size.
- Prompt identity.
- Sampling configuration.
- Generated token count.
- Prompt throughput.
- Generation throughput.
- Time to first token where available.
- Total request time.
- RAM and VRAM usage.
- GPU power and temperatures.
- Errors and truncation.

Do not claim performance improvements from uncontrolled comparisons.

Support repeatable benchmark workloads and exportable results.

Energy-efficiency measurements should distinguish GPU-only consumption from whole-system consumption.

Benchmarking is a later feature, not a prerequisite for a working manual launcher.

## 20. Configuration persistence

Save application configuration locally in an appropriate Linux user configuration directory.

Use versioned, validated configuration schemas.

Configuration must survive:

- Application closure.
- Linux reboot.
- Application updates.
- Backend changes.
- Changes to model locations.

Provide:

- Atomic configuration writes.
- Configuration backup.
- Schema migration.
- Import and export.
- Recovery from corrupted settings.
- Validation of missing paths.
- Clear handling of unavailable devices.

Do not include API secrets in ordinary profile exports.

Record the configuration actually used at launch, not just the requested GUI values.

Where automatic fitting alters effective allocation, capture the backend-reported result separately.

## 21. Architecture requirements

Keep the architecture modular.

Suggested logical boundaries:

- Graphical user interface.
- Application services.
- Configuration and profile management.
- Hardware discovery.
- Driver discovery.
- Backend discovery.
- Model discovery.
- Command generation.
- Process supervision.
- API client.
- Telemetry collection.
- Log parsing.
- Benchmark management.
- Credential management.

The final physical project structure and technology stack require approval.

Avoid placing process management, model discovery, monitoring and business logic directly inside GUI event handlers.

Use interfaces or equivalent abstractions where beneficial for testing and platform independence.

Provide unit tests for important logic, particularly:

- Configuration validation.
- Backend argument generation.
- Driver detection.
- Model discovery.
- Log parsing.
- Secret redaction.
- Profile persistence.
- Process lifecycle decisions.

Use mock processes and fixtures where actual GPU hardware is unnecessary.

## 22. Safety and reliability

The existing AIGEN10 environment represents considerable configuration and testing effort.

Protect it.

Do not:

- Recompile or reinstall NVDRIVER without approval.
- Change GRUB configuration.
- Change kernel parameters.
- Modify Secure Boot settings.
- Change GPU power limits.
- Modify Resizable BAR settings.
- Modify existing firmware.
- Alter NVIDIA system libraries.
- Change the global dynamic linker configuration.
- Delete existing model files.
- Execute destructive installation scripts.
- Install unnecessary privileged services.

An earlier NVDRIVER installer invocation using `--help` unexpectedly performed installation and caused a black-screen recovery incident.

Never assume installer help flags are harmless. Inspect unfamiliar scripts before execution.

Existing system recovery snapshots and NVDRIVER backups must be preserved.

The management application must remain independent of experimental driver development.

## 23. Development methodology — CDSD

Apply Checkpoint-Driven Specification-Based Development as appropriate.

We are currently piloting CDSD on GDGModel Studio and want to evaluate its reuse on additional projects.

The methodology combines:

- Specification-driven development.
- Stage-gate approvals.
- Stable requirement identifiers.
- Stable implementation task identifiers.
- Defined architectural boundaries.
- Small focused agent prompts.
- Evidence-based acceptance criteria.
- Persistent checkpoints.
- Git milestones.
- Recovery across sessions and models.
- Independent verification of agent reports.

Maintain a single authoritative task registry.

Suggested development-state documents:

- `REQUIREMENTS.md`
- `ARCHITECTURE.md`
- `TASK_REGISTRY.md`
- `DEVELOPMENT_STATE.md`
- `CHECKPOINT.md`
- `DECISIONS.md`
- `TEST_PLAN.md`
- `PERFORMANCE_BASELINE.md`
- `PROMPT_EXECUTION_REPORT.md`

Final document names and structure may be refined during requirements definition.

### Development agent rules

Every development prompt should specify:

- Authorised task identifier.
- Current checkpoint.
- Scope.
- Required files or components.
- Architectural constraints.
- Explicit exclusions.
- Acceptance criteria.
- Required tests.
- Required completion evidence.
- Checkpoint update requirements.

Agents must not begin unrelated tasks or silently broaden the implementation scope.

Do not accept a completion report simply because the agent claims success.

Verify the actual files, build results, tests and relevant Git changes.

### Prompt execution reporting

Maintain a cumulative report containing:

- Task identifier.
- Estimated agent execution duration.
- Actual agent execution duration.
- Reporting duration where measured.
- Independent verification duration.
- Retries and failed attempts.
- Estimate variance.
- Model and backend configuration.
- Relevant inference performance.
- Acceptance outcome.

Distinguish measured results from assumptions and unmeasured time.

## 24. Proposed implementation phases

### Phase 0 — Discovery and baseline preservation

- Verify the currently running inference configuration.
- Record actual backend arguments without exposing secrets.
- Confirm active driver and libraries.
- Confirm effective context and cache allocation.
- Record current hardware and model metadata.
- Preserve the working launch command.
- Establish a reproducible baseline.

Gate: Baseline independently verified and preserved.

### Phase 1 — Requirements and architecture

- Formalise requirements.
- Assign stable requirement identifiers.
- Select the GUI framework.
- Define application architecture.
- Define configuration schemas.
- Define process management behaviour.
- Define security requirements.
- Establish the test strategy.

Gate: User approval of specification and architecture.

### Phase 2 — Minimum viable inference manager

Implement:

- Backend selection.
- Model selection.
- Driver detection.
- Baseline configuration.
- Manual start.
- Manual stop.
- Server status.
- Log display.
- Configuration persistence.
- API readiness checks.

Gate: Successfully launch the existing proven configuration from the GUI without changing inference behaviour.

### Phase 3 — Configuration and profiles

Implement:

- Editable inference parameters.
- Configuration validation.
- Protected baseline profile.
- Additional profiles.
- Command preview.
- Profile comparison.
- Import and export.

Gate: Alternative configurations can be tested and the baseline restored reliably.

### Phase 4 — Monitoring

Implement:

- GPU telemetry.
- CPU and RAM telemetry.
- Inference timing.
- Context usage.
- Active slot monitoring.
- Error and truncation indicators.
- Performance history.

Gate: Monitoring accuracy verified and overhead measured.

### Phase 5 — Benchmarking

Implement:

- Repeatable benchmark workloads.
- Result storage.
- Configuration comparison.
- Performance graphs.
- Regression detection.
- Diagnostic exports.

Gate: Reproducible experiments with trustworthy evidence.

### Phase 6 — Packaging and acceptance

Implement:

- Manual desktop launcher.
- User-level installation.
- Dependency validation.
- Configuration migration.
- Documentation.
- Recovery procedures.
- Final regression tests.

Gate: User acceptance.

No automatic inference startup is permitted in any phase.

## 25. First-release acceptance criteria

The application is initially acceptable when it can:

1. Launch manually from the Ubuntu desktop.
2. Discover or select the existing backend.
3. Discover or select the existing Qwen4 model.
4. Detect the active GPU driver.
5. Use the correct libraries.
6. Load the protected baseline profile.
7. Start inference manually.
8. Report when the server becomes available.
9. Serve Visual Studio Insiders through the existing API endpoint.
10. Display server logs.
11. Stop inference gracefully.
12. Release GPU resources after stopping.
13. Persist configuration across application restarts.
14. Restart inference manually.
15. Restore the protected baseline after configuration experimentation.
16. Avoid materially degrading inference performance.
17. Operate without modifying existing drivers or model files.
18. Avoid automatic inference startup.
19. Avoid exposing API credentials in logs.
20. Recover sensibly from invalid configuration and startup failure.

Additional monitoring and benchmarking features can be delivered incrementally.

## 26. Outstanding verification items

Before implementation begins, confirm:

- Exact active standalone server arguments.
- Actual context capacity and unified cache pool size.
- Actual K/V cache data types.
- Effective GPU tensor and layer placement.
- Current backend version and executable identity.
- Current active driver.
- Current CPU thread and batch settings.
- Whether the backend supports an API key file.
- Preferred GUI framework.
- Preferred project directory and repository structure.
- Required behaviour when the GUI closes while inference is running.
- Whether existing externally launched servers should be attachable.
- Whether the application should eventually support additional inference engines.

Do not unnecessarily interrupt a currently running development workload to collect this information.

## 27. Current parallel development activity

GDGModel Studio is a separate project using CDSD.

Two real development workloads have now completed using the standalone inference server, according to the user.

The most recent task was P2-04 Implementation.

### P2-04 performance and recovery evidence

- Total reported execution time: 66 minutes.
- Configured context capacity: 98,304 tokens.
- Context overflow: HTTP 400 for a request containing 99,673 tokens.
- Recovery intervention: user instructed the development agent to resume.
- No server restart or context capacity increase was reported.
- Agent subsequently completed the task.
- Final context occupancy: 50,204 tokens.
- Final context utilisation: approximately 51%.
- Observed generation throughput across seven final requests: 49.98–53.70 tokens per second.
- Weighted generation throughput across those requests: approximately 52 tokens per second.
- No truncation reported in the seven final requests.
- Observed prefix similarity during recovery: 98.1–99.9%.

The precise mechanism used by the client to reduce context has not been established.

The 66-minute duration is the reported overall agent execution duration. Recovery time, reporting time and individual tool execution durations were not separately measured.

Independent implementation verification and CDSD acceptance remain pending.

Retain the existing 98,304-token inference configuration as the working baseline, subject to independent verification of the effective launch arguments.

Do not mix GDGModel Studio implementation tasks with Inference Manager implementation tasks.

## 28. Instructions for the new conversation

Begin by acknowledging this handover and establishing the project state.

Then:

1. Summarise the project objectives.
2. Identify verified facts and outstanding assumptions.
3. Propose a controlled Phase 0 baseline verification.
4. Preserve the current working inference configuration.
5. Discuss the most suitable GUI framework.
6. Establish the CDSD requirements and architectural process.
7. Obtain approval before implementation.

Do not start with a large implementation prompt.

Do not repeat previously completed driver investigations without a specific reason.

Do not recommend hardware upgrades as the starting point.

Our objective is to build a convenient, configurable management interface around a proven high-performance inference backend.

**The user must remain in control of when inference starts and stops.**

## 29. Development environment and independent inference infrastructure

The preferred development arrangement uses three existing machines.

### DevBoy — Development workstation

- Intel Core i9-13900K.
- 32 GB DDR5 RAM.
- Windows.
- Visual Studio Insiders.
- Existing .NET development environment.
- Git and CDSD development workflows.

Both GDGModel Studio and Inference Manager will be developed on DevBoy using separate solutions and repositories.

### FatBoy — Independent Inference Manager coding server

- Intel Core i9-14900K.
- 32 GB DDR5-6000 RAM.
- MSI RTX 5070 Ti 16 GB.
- Windows.
- LM Studio installed.
- VS Code installed.

FatBoy will provide local AI-assisted development for the Inference Manager, independently of AIGEN10.

Proposed OpenAI-compatible endpoint:

`http://fatboy:1234/v1`

The endpoint must be enabled, secured and verified.

### Existing FatBoy models

- GPT-OSS-20B — 12.11 GB.
- Qwen3.6-35B-A3B — 22.07 GB.
- Qwen3-Coder-30B-A3B-Instruct — 18.63 GB.
- Qwen3.8-27B — 17.74 GB.
- Qwen4-35B-A3B — 36.98 GB.
- Gemma-4-26B-A4B-QAT — 15.63 GB.
- Gemma-4-12B — 7.56 GB.
- Qwen3.5-9B — 10.45 GB.
- Nomic embedding model.

### Initial model selection

Proposed testing order:

1. GPT-OSS-20B.
2. Qwen3.6-35B-A3B.
3. Qwen3-Coder-30B-A3B-Instruct.

Select the production model using measured coding quality, requirements compliance, tool reliability, memory consumption and total implementation duration.

Do not select solely on generation throughput.

No additional model downloads are initially required.

### FatBoy virtualisation status

WSL software was installed, but no Linux distribution is installed.

Virtual Machine Platform is enabled. Firmware virtualisation is reported disabled.

WSL2 is therefore not currently operational.

Do not enable BIOS virtualisation solely for this project. FatBoy is also a gaming machine, and the proposed native Windows development arrangement does not require WSL2.

### AIGEN10 — Linux deployment and acceptance testing

AIGEN10 will continue providing standalone Qwen4 inference for GDGModel Studio.

It will also serve as the native Linux deployment target for the Inference Manager.

Using FatBoy as an independent coding server allows the Inference Manager to start, stop and restart AIGEN10's inference process without disconnecting its own development agent.

Use simulated processes and fixtures during early development. Conduct actual inference lifecycle testing during controlled integration and acceptance stages.

### Supervising assistant

Atlas (ChatGPT) will supervise requirements, architecture, CDSD checkpoints, agent prompts, independent verification and acceptance.

The local coding model will implement explicitly authorised development tasks.

The user remains responsible for stage-gate approvals and final acceptance.
