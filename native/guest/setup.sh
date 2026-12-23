# Собирает диск: сначала всё ставится в память, затем одним махом переезжает на чистый диск — так на нём нет мусора от удалённого
set -e
mkdir -p /new; mount -t tmpfs -o size=800m new /new; cd /new
tar xzf /root.tar.gz
echo nisland > etc/hostname
printf '127.0.0.1 localhost nisland\n' > etc/hosts
printf 'https://dl-cdn.alpinelinux.org/alpine/v3.25/main\nhttps://dl-cdn.alpinelinux.org/alpine/v3.25/community\n' > etc/apk/repositories
mount -o bind /dev dev; mount -o bind /proc proc
for i in 1 2 3; do apk --root /new update && break; done
apk --root /new --no-cache add python3 py3-pip py3-numpy py3-pillow py3-matplotlib font-dejavu curl ca-certificates-bundle '!py3-numpy-tests'
echo 'Это Linux агента. Он живёт внутри N-Island и не видит файлов Windows.' > etc/motd
P=usr/lib/python3.14
find $P -type d \( -name test -o -name tests \) -prune -exec rm -rf {} + 2>/dev/null || true
rm -rf $P/ensurepip $P/idlelib $P/turtledemo $P/site-packages/matplotlib/mpl-data/sample_data usr/share/man usr/share/doc var/cache/apk/*
# первый график не должен ждать, пока найдутся шрифты
chroot /new /usr/bin/python3 -c 'import matplotlib; matplotlib.use("Agg"); import matplotlib.pyplot as p; from matplotlib import font_manager; p.plot([1,2]); p.savefig("/tmp/x.png")'
mkdir -p usr/lib/nibox usr/local/bin; cp /warm.py usr/lib/nibox/; ln -s /sbin/nibox usr/local/bin/python3; ln -s /sbin/nibox usr/local/bin/python
rm -rf tmp/*; ls -la root/.cache root/.config 2>/dev/null || true
umount dev proc
du -sm usr lib root | cat; du -m usr | sort -rn | head -14
mke2fs -q -t ext4 -b 4096 -N 120000 -m 0 -J size=16 -O ^metadata_csum -E lazy_itable_init=0,nodiscard /dev/vda
mkdir -p /disk; mount -t ext4 /dev/vda /disk
tar cf - -C /new . | tar xf - -C /disk
sync; umount /disk
