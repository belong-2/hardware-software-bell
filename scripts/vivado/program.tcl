source [file join [file dirname [file normalize [info script]]] "common.tcl"]

if {![file exists $project_file]} {
    error "Vivado project not found: $project_file"
}

open_project $project_file
set bitfile [file join [get_property DIRECTORY [get_runs impl_1]] "${top_entity}.bit"]

if {![file exists $bitfile]} {
    error "Bitstream does not exist. Run the FPGA build first: $bitfile"
}

open_hw_manager
connect_hw_server
open_hw_target

set devices [get_hw_devices -quiet -filter {PART =~ "xc7a35t*"}]
if {[llength $devices] == 0} {
    error "Basys 3 Artix-7 xc7a35t device was not found."
}
set device [lindex $devices 0]
current_hw_device $device

puts "=== Programming Basys 3 ==="
puts "Device:    $device"
puts "Bitstream: $bitfile"

set_property PROGRAM.FILE $bitfile $device
program_hw_devices $device
refresh_hw_device $device

puts "=== FPGA PROGRAMMING COMPLETE ==="
close_hw_target
close_hw_manager
close_project
