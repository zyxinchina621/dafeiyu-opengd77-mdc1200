#include <stdlib.h>
#include "functions/mdc_decode.h"
#include "usb/usb_com.h"
#include "functions/mdc1200.h"

// ����ȫ�ֱ���
mdc_decoder_t decoder;

/*
 mdc_decoder_init
 initialize the global decoder object

 parameters: int sampleRate - the sampling rate in Hz

 returns: none
*/
void mdc_decoder_init(int sampleRate) {
    int i;

 	decoder.incru = 644245094;
	decoder.good = 0;
	decoder.indouble = 0;
	decoder.level = 0;

	for(i=0; i<MDC_ND; i++)
	{
		decoder.du[i].thu = i * 2 * (0x80000000 / MDC_ND);
		decoder.du[i].xorb = 0;
		decoder.du[i].invert = 0;
		decoder.du[i].shstate = -1;
		decoder.du[i].shcount = 0;
	}
}

static void _clearbits(mdc_decoder_t *decoder, int x)
{
	int i;
	for(i=0; i<112; i++)
		decoder->du[x].bits[i] = 0;
}

static void _gofix(unsigned char *data)
{
	int i, j, b, k;
	int csr[7];
	int syn;
	int fixi,fixj;
	int ec;

	syn = 0;
	for(i=0; i<7; i++)
		csr[i] = 0;

	for(i=0; i<7; i++)
	{
		for(j=0; j<=7; j++)
		{
			for(k=6; k > 0; k--)
				csr[k] = csr[k-1];

			csr[0] = (data[i] >> j) & 0x01;
			b = csr[0] + csr[2] + csr[5] + csr[6];
			syn <<= 1;
			if( (b & 0x01) ^ ((data[i+7] >> j) & 0x01) )
			{
				syn |= 1;
			}
			ec = 0;
			if(syn & 0x80) ++ec;
			if(syn & 0x20) ++ec;
			if(syn & 0x04) ++ec;
			if(syn & 0x02) ++ec;
			if(ec >= 3)
			{
				syn ^= 0xa6;
				fixi = i;
				fixj = j-7;
				if(fixj < 0)
				{
					--fixi;
					fixj += 8;
				}
				if(fixi >= 0)
					data[fixi] ^= 1<<fixj; // flip
			}
		}
	}


}

static mdc_u16_t _flip(mdc_u16_t crc, mdc_int_t bitnum)
{
	mdc_u16_t crcout, i, j;

	j = 1;
	crcout = 0;

	for (i=1<<(bitnum-1); i; i>>=1)
	{
		if (crc & i)
			 crcout |= j;
		j<<= 1;
	}
	return (crcout);
}


static mdc_u16_t _docrc(mdc_u8_t *p, int len)
{
	mdc_int_t i, j;
	mdc_u16_t c;
	mdc_int_t bit;
	mdc_u16_t crc = 0x0000;

	for (i=0; i<len; i++)
	{
		c = (mdc_u16_t)*p++;

		c = _flip(c, 8);

		for (j=0x80; j; j>>=1)
		{
			bit = crc & 0x8000;
			crc<<= 1;
			if (c & j)
				bit^= 0x8000;
			if (bit)
				crc^= 0x1021;
		}
	}

	crc = _flip(crc, 16);
	crc ^= 0xffff;
	crc &= 0xFFFF;

	return(crc);
}


static void _procbits(mdc_decoder_t *decoder, int x)
{
	mdc_int_t lbits[112];
	mdc_int_t lbc = 0;
	mdc_int_t i, j, k;
	mdc_u8_t data[14];
	mdc_u16_t ccrc;
	mdc_u16_t rcrc;

	for(i=0; i<16; i++)
	{
		for(j=0; j<7; j++)
		{
			k = (j*16) + i;
			lbits[lbc] = decoder->du[x].bits[k];
			++lbc;
		}
	}

	for(i=0; i<14; i++)
	{
		data[i] = 0;
		for(j=0; j<8; j++)
		{
			k = (i*8)+j;

			if(lbits[k])
				data[i] |= 1<<j;
		}
	}

	_gofix(data);

	ccrc = _docrc(data, 4);
	rcrc = data[5] << 8 | data[4];

	if(ccrc == rcrc)
	{

		if(decoder->du[x].shstate == 2)
		{
			decoder->extra0 = data[0];
			decoder->extra1 = data[1];
			decoder->extra2 = data[2];
			decoder->extra3 = data[3];

			for(k=0; k<MDC_ND; k++)
				decoder->du[k].shstate = -1;

			decoder->good = 2;
			decoder->indouble = 0;

		}
		else
		{
			if(!decoder->indouble)
			{
				decoder->good = 1;
				decoder->op = data[0];
				decoder->arg = data[1];
				decoder->unitID = (data[2] << 8) | data[3];

				switch(data[0])
				{
				/* list of opcode that mean 'double packet' */
				case 0x35:
				case 0x55:
					decoder->good = 0;
					decoder->indouble = 1;
					decoder->du[x].shstate = 2;
					decoder->du[x].shcount = 0;
					_clearbits(decoder, x);
					break;
				default:
					for(k=0; k<MDC_ND; k++)
						decoder->du[k].shstate = -1;	// only in the single-packet case, double keeps rest going
					break;
				}
			}
			else
			{
				// any subsequent good decoder allowed to attempt second half
				decoder->du[x].shstate = 2;
				decoder->du[x].shcount = 0;
				_clearbits(decoder, x);
			}
		}

	}
	else
	{

		decoder->du[x].shstate = -1;
	}

}


static int _onebits(mdc_u32_t n)
{
	int i=0;
	while(n)
	{
		++i;
		n &= (n-1);
	}
	return i;
}

static void _shiftin(mdc_decoder_t *decoder, int x)
{
	int bit = decoder->du[x].xorb;
	int gcount;

	switch(decoder->du[x].shstate)
	{
	case -1:
		decoder->du[x].synchigh = 0;
		decoder->du[x].synclow = 0;
		decoder->du[x].shstate = 0;
		// deliberately fall through
	case 0:
		decoder->du[x].synchigh <<= 1;
		if(decoder->du[x].synclow & 0x80000000)
			decoder->du[x].synchigh |= 1;
		decoder->du[x].synclow <<= 1;
		if(bit)
			decoder->du[x].synclow |= 1;

		gcount = _onebits(0x000000ff & (0x00000007 ^ decoder->du[x].synchigh));
		gcount += _onebits(0x092a446f ^ decoder->du[x].synclow);

		if(gcount <= MDC_GDTHRESH)
		{
 //printf("sync %d  %x %x \n",gcount,decoder->du[x].synchigh, decoder->du[x].synclow);
			decoder->du[x].shstate = 1;
			decoder->du[x].shcount = 0;
			_clearbits(decoder, x);
		}
		else if(gcount >= (40 - MDC_GDTHRESH))
		{
 //printf("isync %d\n",gcount);
			decoder->du[x].shstate = 1;
			decoder->du[x].shcount = 0;
			decoder->du[x].xorb = !(decoder->du[x].xorb);
			decoder->du[x].invert = !(decoder->du[x].invert);
			_clearbits(decoder, x);
		}
		return;
	case 1:
	case 2:
		decoder->du[x].bits[decoder->du[x].shcount] = bit;
		decoder->du[x].shcount++;
		if(decoder->du[x].shcount > 111)
		{
			_procbits(decoder, x);
		}
		return;

	default:
		return;
	}
}


/*
 mdc_decoder_process_samples
 process incoming samples using the global decoder object
 (currently limited to 8-bit unsigned samples)

 parameters: unsigned char *samples - pointer to 8-bit unsigned samples
             int numSamples - count of the number of samples in buffer

 returns: 0 if more samples are needed
         -1 if an error occurs
          1 if a decoded single packet is available to read
          2 if a decoded double packet is available to read
*/
int mdc_decoder_process_samples(int *samples, int numSamples) {
	mdc_int_t i, j;
	int sample;
	mdc_int_t value;

	for(i = 0; i<numSamples; i++)
	{
		sample = samples[i];

		value = (mdc_int_t) sample;

		for(j=0; j<MDC_ND; j++)
		{
			mdc_u32_t lthu = decoder.du[j].thu;
			decoder.du[j].thu += decoder.incru;
			if(decoder.du[j].thu < lthu) // wrapped
			{
				if(value > 0)
					decoder.du[j].xorb = 1;
				else
					decoder.du[j].xorb = 0;
				if(decoder.du[j].invert)
					decoder.du[j].xorb = !(decoder.du[j].xorb);
				_shiftin(&decoder, j);
			}
		}
	}



	if(decoder.good)
		return decoder.good;

	return 0;
}

/*
 mdc_decoder_get_packet
 retrieve last successfully decoded data packet from the global decoder object

 parameters: unsigned char *op      - pointer to where to store "opcode"
             unsigned char *arg     - pointer to where to store "argument"
             unsigned short *unitID - pointer to where to store "unit ID"

 returns: -1 if error, 0 otherwise
*/
int mdc_decoder_get_packet(unsigned char *op, unsigned char *arg, unsigned short *unitID) {
    if (decoder.good != 1)
        return -1;

    if (op)
        *op = decoder.op;

    if (arg)
        *arg = decoder.arg;

    if (unitID)
        *unitID = decoder.unitID;

    decoder.good = 0;

    return 0;
}

/*
 mdc_decoder_get_double_packet
 retrieve last successfully decoded double-length packet from the global decoder object

 parameters: unsigned char *op      - pointer to where to store "opcode"
             unsigned char *arg     - pointer to where to store "argument"
             unsigned short *unitID - pointer to where to store "unit ID"
             unsigned char *extra0  - pointer to where to store 1st extra byte
             unsigned char *extra1  - pointer to where to store 2nd extra byte
             unsigned char *extra2  - pointer to where to store 3rd extra byte
             unsigned char *extra3  - pointer to where to store 4th extra byte

 returns: -1 if error, 0 otherwise
*/
int mdc_decoder_get_double_packet(unsigned char *op, unsigned char *arg, unsigned short *unitID,
                                  unsigned char *extra0, unsigned char *extra1, unsigned char *extra2, unsigned char *extra3) {
    if (decoder.good != 2)
        return -1;

    if (op)
        *op = decoder.op;

    if (arg)
        *arg = decoder.arg;

    if (unitID)
        *unitID = decoder.unitID;

    if (extra0)
        *extra0 = decoder.extra0;
    if (extra1)
        *extra1 = decoder.extra1;
    if (extra2)
        *extra2 = decoder.extra2;
    if (extra3)
        *extra3 = decoder.extra3;

    decoder.good = 0;

    return 0;
}
