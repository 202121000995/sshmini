#include <sys/ioctl.h>
#include <unistd.h>
#include <util.h>

#define SSHMINI_EXPORT __attribute__((visibility("default")))

SSHMINI_EXPORT int sshmini_spawnpty(
    int *master,
    const char *executable,
    char *const arguments[],
    char *const environment[],
    const char *working_directory,
    unsigned short rows,
    unsigned short columns,
    unsigned short pixel_width,
    unsigned short pixel_height)
{
    struct winsize size = {
        .ws_row = rows,
        .ws_col = columns,
        .ws_xpixel = pixel_width,
        .ws_ypixel = pixel_height
    };

    int process_id = forkpty(master, 0, 0, &size);
    if (process_id != 0)
    {
        return process_id;
    }

    if (working_directory != 0 && chdir(working_directory) != 0)
    {
        _exit(126);
    }

    execve(executable, arguments, environment);
    _exit(127);
}

SSHMINI_EXPORT int sshmini_resizepty(
    int master,
    unsigned short rows,
    unsigned short columns,
    unsigned short pixel_width,
    unsigned short pixel_height)
{
    struct winsize size = {
        .ws_row = rows,
        .ws_col = columns,
        .ws_xpixel = pixel_width,
        .ws_ypixel = pixel_height
    };

    return ioctl(master, TIOCSWINSZ, &size);
}
