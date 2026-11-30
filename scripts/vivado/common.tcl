# Shared Vivado paths/settings for Helpdesk Bell.
set script_dir   [file dirname [file normalize [info script]]]
set repo_root    [file normalize [file join $script_dir "../.."]]
set project_name "helpdesk_bell"
set top_entity   "helpdesk_bell_top"
set fpga_part    "xc7a35tcpg236-1"

set fpga_dir        [file join $repo_root "fpga"]
set rtl_dir         [file join $fpga_dir "rtl"]
set constraints_dir [file join $fpga_dir "constraints"]
set sim_dir         [file join $fpga_dir "sim"]
set build_root      [file join $repo_root "build" "vivado"]
set project_dir     [file join $build_root $project_name]
set project_file    [file join $project_dir "${project_name}.xpr"]

proc find_files_recursive {root patterns} {
    set found {}
    if {![file isdirectory $root]} {
        return $found
    }

    foreach pattern $patterns {
        set found [concat $found [glob -nocomplain -directory $root $pattern]]
    }

    foreach child [glob -nocomplain -directory $root -types d *] {
        set found [concat $found [find_files_recursive $child $patterns]]
    }

    return [lsort -unique $found]
}

proc require_files {files description directory} {
    if {[llength $files] == 0} {
        error "No $description found under: $directory"
    }
}
