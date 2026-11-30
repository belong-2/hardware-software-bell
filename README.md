# Helpdesk Bell

Helpdesk Bell is an end-to-end hardware/software project that turns a physical button press into an event that can be processed by a Windows system and integrated with Microsoft Teams.

The project intentionally spans the entire stack:

- **VHDL / FPGA** for the physical button interface and digital logic
- **Raspberry Pi Pico firmware** for the embedded USB device
- **WinUSB** for communication between the Pico and Windows
- **C# / .NET Windows Service** for host-side processing
- **Microsoft Teams Agent** for user-facing integration
- **KiCad** for the custom PCB design
- **Tcl / Vivado** scripts for reproducible FPGA builds

The goal was to build the complete integration path rather than treating the hardware, firmware, host software, and Teams components as unrelated projects.

## Architecture

```text
Physical Button
      |
      v
Artix-7 FPGA / VHDL
      |
      v
Raspberry Pi Pico
      |
      | USB
      v
WinUSB / Windows Interface
      |
      v
Windows Service / C# / .NET
      |
      v
Microsoft Teams Agent
```

The repository also contains the KiCad design for moving the hardware from a breadboard prototype to a manufactured PCB.

## Repository Structure

```text
hardware-software-bell/
|
+-- docs/
|   +-- protocol/             Protocol/interface documentation
|
+-- fpga/                     FPGA VHDL source and constraints
|
+-- helpdesk_bell_pico/       Raspberry Pi Pico firmware
|
+-- kicad/                    PCB schematic and board design
|
+-- scripts/
|   +-- vivado/               Vivado project/build/program automation
|
+-- teams/                    Microsoft Teams Agent
|
+-- windows/                  Windows/.NET host components and service
|
+-- workspaces/               Development workspace configuration
|
+-- HelpdeskBell.slnx         .NET solution
+-- LICENSE
+-- README.md
```

# Components

## 1. FPGA / VHDL

The FPGA portion provides the digital logic used by the physical bell interface.

The current design targets a **Digilent Basys 3** development board using the AMD/Xilinx **Artix-7 XC7A35T** FPGA:

```text
xc7a35tcpg236-1
```

The top-level VHDL entity is:

```text
helpdesk_bell_top
```

### Requirements

- Digilent Basys 3 or compatible Artix-7 target
- AMD/Xilinx Vivado
- USB connection to the FPGA programming interface

### Source Layout

The FPGA project is intentionally generated from source rather than relying on a checked-in Vivado project as the authoritative source.

The important directories are:

```text
fpga/rtl/
fpga/constraints/
fpga/sim/
scripts/vivado/
```

VHDL source uses **VHDL-2008**.

### Building

Vivado Tcl automation is located under:

```text
scripts/vivado/
```

The scripts discover synthesizable VHDL, simulation sources, and XDC constraints from the repository and synchronize them with the generated Vivado project.

A normal build performs:

1. Source discovery
2. Compile-order update
3. VHDL synthesis
4. FPGA implementation
5. Bitstream generation

The resulting `.bit` file is generated under the Vivado build directory.

### Programming the Basys 3

The programming script:

```text
scripts/vivado/program.tcl
```

connects to the Vivado hardware server, locates the Artix-7 device, and programs the generated bitstream.

The FPGA must be connected and visible to Vivado Hardware Manager before running the programming script.

---

## 2. Raspberry Pi Pico Firmware

The Raspberry Pi Pico acts as the embedded interface between the hardware logic and the Windows host.

Firmware source is located in:

```text
helpdesk_bell_pico/
```

### Requirements

- Raspberry Pi Pico
- Pico development toolchain used by the project
- USB connection to the Windows host

The firmware must be built and flashed onto the Pico before the Windows side can communicate with the device.

The Pico participates in the project's USB protocol rather than requiring the Windows service to interact directly with FPGA hardware.

Refer to:

```text
docs/protocol/
```

for protocol-specific information.

---

## 3. Windows / WinUSB Interface

The Windows portion provides the host-side interface to the physical device.

Source is located under:

```text
windows/
```

with the .NET solution rooted at:

```text
HelpdeskBell.slnx
```

### Requirements

- Windows
- Current project-compatible .NET SDK
- Visual Studio or the `dotnet` CLI
- Raspberry Pi Pico connected over USB
- Appropriate WinUSB device configuration

The Windows software communicates with the embedded device through **WinUSB**, separating the USB transport implementation from the higher-level bell logic.

This layer is responsible for receiving events from the physical device and making them available to the service/application layer.

---

## 4. Windows Service

The Windows Service is the persistent host-side component of the system.

It bridges the locally attached hardware with higher-level services so that the physical bell does not depend on an interactive user application remaining open.

### Requirements

- Windows
- .NET runtime matching the project
- WinUSB/device access functioning correctly
- Permission to install and run a Windows Service

Before installing the service, the USB/device layer should be tested independently. This makes it much easier to distinguish USB or firmware problems from Windows Service configuration problems.

---

## 5. Microsoft Teams Agent

The Teams portion provides the user-facing integration for notifications and interaction.

Source and configuration are located under:

```text
teams/
```

### Requirements

Development of this portion requires the Microsoft Teams / Microsoft 365 development tooling used by the project and access to an appropriate Microsoft 365 tenant.

Local environment-specific configuration is **not committed to the repository**.

Examples include:

```text
teams/env/.env.local
teams/env/.env.*.user
```

These files may contain tenant-specific configuration or secrets and are intentionally excluded through `.gitignore`.

Tracked environment files such as:

```text
teams/env/.env.dev
teams/env/.env.playground
```

are intended to contain only non-secret/shareable configuration.

### Important

Do **not** commit:

- Client secrets
- Access tokens
- Passwords
- Private keys
- Tenant-specific information that should remain private

Create the required local environment configuration for your own Microsoft 365 environment instead.

---

## 6. KiCad PCB

PCB design files are located under:

```text
kicad/
```

The PCB represents the transition from the original breadboard prototype to a reproducible hardware implementation.

### Requirements

- KiCad
- The project libraries/footprints referenced by the design
- Components specified by the schematic/BOM

The KiCad project can be used to inspect:

- Schematic design
- Component selection
- PCB placement
- Routing
- Manufacturing data

Before manufacturing a board, run the relevant **ERC** and **DRC** checks in KiCad and independently verify component footprints, orientations, and pin assignments.

Hardware manufacturing files should always be reviewed against the actual parts being ordered.

# Recommended Bring-Up Order

Because Helpdesk Bell crosses several hardware and software boundaries, getting the pieces working individually is considerably easier than debugging the entire stack simultaneously.

A practical bring-up sequence is:

### 1. FPGA

```text
Button -> FPGA logic
```

Confirm that the FPGA correctly detects and processes the physical input.

### 2. Pico

```text
FPGA -> Pico
```

Flash the firmware and verify that the embedded side receives and processes the expected signals.

### 3. USB / WinUSB

```text
Pico -> USB -> Windows
```

Confirm that Windows recognizes the device and that host software can communicate with it.

### 4. Windows Service

```text
Pico -> WinUSB -> Windows Service
```

Verify the complete local hardware-to-service path before introducing external services.

### 5. Teams

```text
Windows Service -> Teams
```

Configure the required Microsoft 365 environment and validate the software integration.

### 6. Full Integration

```text
Button
  |
  v
FPGA
  |
  v
Pico
  |
  v
USB / WinUSB
  |
  v
Windows Service
  |
  v
Teams
```

Debugging the system in this order provides a known-good boundary at each layer.

# Security

Secrets and machine-specific environment configuration should never be committed.

The repository `.gitignore` excludes local Teams configuration including:

```text
env/.env.*.user
env/.env.local
.env
```

Before publishing changes, it is still good practice to verify that no credentials have accidentally been staged or committed.

For example:

```powershell
git ls-files | Select-String -Pattern '\.env|localConfigs|localstore'
```

and:

```powershell
git grep -niE "CLIENT_SECRET|SECRET|PASSWORD|TOKEN|API_KEY|PRIVATE_KEY|CONNECTION_STRING"
```

Repository history should also be considered if a secret was ever committed, since adding a file to `.gitignore` does not remove it from previous commits.

# Project Status

Helpdesk Bell is primarily an engineering and integration project rather than a finished commercial product.

It demonstrates the complete path from physical electronics through programmable logic, embedded firmware, USB communication, Windows software, and Microsoft Teams integration.

That also means individual portions may require adaptation for different hardware, Windows configurations, or Microsoft 365 environments.

# License

See `LICENSE`.

---

## Why This Project Exists

Sometimes software shouldn't begin with a mouse click, REST request, or touchscreen.

Sometimes someone should be able to walk up to a desk and **press a damn button**.

This project explores everything that has to happen between that button press and a modern information system receiving the event.
