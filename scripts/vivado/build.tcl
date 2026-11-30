source [file join [file dirname [file normalize [info script]]] "common.tcl"]

if {![file exists $project_file]} {
    error "Vivado project not found. Run scripts/vivado/create_project.tcl first: $project_file"
}

open_project $project_file

# Keep the generated project synchronized with Git-controlled source folders.
set rtl_files [find_files_recursive $rtl_dir [list "*.vhd" "*.vhdl"]]
set xdc_files [find_files_recursive $constraints_dir [list "*.xdc"]]
set sim_files [find_files_recursive $sim_dir [list "*.vhd" "*.vhdl"]]
require_files $rtl_files "synthesizable VHDL files" $rtl_dir
require_files $xdc_files "XDC constraint files" $constraints_dir

set old_rtl [get_files -quiet -of_objects [get_filesets sources_1] -filter {FILE_TYPE == VHDL || FILE_TYPE == "VHDL 2008"}]
if {[llength $old_rtl] > 0} {
    remove_files -fileset sources_1 $old_rtl
}
add_files -fileset sources_1 $rtl_files
set_property FILE_TYPE {VHDL 2008} [get_files $rtl_files]

set old_xdc [get_files -quiet -of_objects [get_filesets constrs_1] -filter {FILE_TYPE == XDC}]
if {[llength $old_xdc] > 0} {
    remove_files -fileset constrs_1 $old_xdc
}
add_files -fileset constrs_1 $xdc_files

set old_sim [get_files -quiet -of_objects [get_filesets sim_1] -filter {FILE_TYPE == VHDL || FILE_TYPE == "VHDL 2008"}]
if {[llength $old_sim] > 0} {
    remove_files -fileset sim_1 $old_sim
}
if {[llength $sim_files] > 0} {
    add_files -fileset sim_1 $sim_files
    set_property FILE_TYPE {VHDL 2008} [get_files $sim_files]
    update_compile_order -fileset sim_1
}

set_property TOP $top_entity [get_filesets sources_1]
update_compile_order -fileset sources_1

puts "========================================"
puts " HELPDESK BELL - FPGA BUILD"
puts " Part: [get_property PART [current_project]]"
puts " Top:  [get_property TOP [get_filesets sources_1]]"
puts "========================================"
puts "Compile order:"
foreach f [get_files -compile_order sources -used_in synthesis] {
    puts "  [file tail $f]"
}

reset_run synth_1
reset_run impl_1

puts "=== Running synthesis ==="
launch_runs synth_1 -jobs 8
wait_on_run synth_1
set synth_status [get_property STATUS [get_runs synth_1]]
if {$synth_status ne "synth_design Complete!"} {
    error "Synthesis failed or stopped. Status: $synth_status"
}

puts "=== Running implementation and bitstream generation ==="
launch_runs impl_1 -to_step write_bitstream -jobs 8
wait_on_run impl_1
set impl_status [get_property STATUS [get_runs impl_1]]
if {$impl_status ne "write_bitstream Complete!"} {
    error "Implementation failed or stopped. Status: $impl_status"
}

set bitfile [file join [get_property DIRECTORY [get_runs impl_1]] "${top_entity}.bit"]
if {![file exists $bitfile]} {
    error "Build completed but bitstream was not found: $bitfile"
}

puts "Bitstream: $bitfile"
close_project
puts "=== FPGA BUILD COMPLETE ==="
